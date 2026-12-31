#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal static class GodotDesignerValidator
    {
        private static readonly Regex FormatPlaceholder = new(@"\{(\d+)(?:,[^}:]+)?(?::[^}]+)?\}", RegexOptions.CultureInvariant);

        public static List<GodotDesignerDiagnostic> Validate(
            GodotDesignerConfig config,
            IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo>? sceneNodes = null)
        {
            var diagnostics = new List<GodotDesignerDiagnostic>();
            if (config == null)
            {
                diagnostics.Add(Error("OBFD001", "绑定配置为空。"));
                return diagnostics;
            }

            if (!EditorNaming.IsValidNamespace(config.Namespace))
                diagnostics.Add(Error("OBFD002", $"命名空间 '{config.Namespace}' 不是合法的 C# 命名空间。", "Namespace"));

            var viewName = (config.ViewName ?? string.Empty).Trim();
            if (!EditorNaming.IsValidIdentifier(viewName))
                diagnostics.Add(Error("OBFD003", $"View 名称 '{viewName}' 不是合法的 C# 类型名。", "ViewName"));

            var windowName = (config.WindowName ?? string.Empty).Trim();
            if (!EditorNaming.IsValidIdentifier(windowName))
                diagnostics.Add(Error("OBFD004", $"Window 名称 '{windowName}' 不是合法的 C# 类型名。", "WindowName"));

            if (viewName.Length > 0 && windowName.Length > 0 && string.Equals(viewName, windowName, StringComparison.OrdinalIgnoreCase))
                diagnostics.Add(Error("OBFD005", "View 名称与 Window 名称不能相同或仅大小写不同。", "WindowName"));

            var contractName = string.IsNullOrWhiteSpace(config.ContractName)
                ? EditorNaming.DefaultContractName(viewName)
                : config.ContractName!.Trim();
            if (!EditorNaming.IsValidIdentifier(contractName))
                diagnostics.Add(Error("OBFD006", $"Contract 接口名 '{contractName}' 不是合法的 C# 接口名。", "ContractName"));
            else if (string.Equals(contractName, viewName, StringComparison.Ordinal) ||
                     string.Equals(contractName, windowName, StringComparison.Ordinal))
                diagnostics.Add(Error("OBFD006", $"Contract 接口名 '{contractName}' 不能与 View 或 Window 同名。", "ContractName"));

            var architecture = (config.ArchitectureType ?? string.Empty).Trim();
            if (architecture.Length == 0)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Warning,
                    "OBFD007",
                    "尚未配置 Architecture 类型；生成的 GetArchitecture() 将抛出 NotImplementedException，运行前需补全。",
                    "ArchitectureType"));
            }
            else if (!EditorNaming.IsValidQualifiedName(architecture))
            {
                diagnostics.Add(Error("OBFD008", $"Architecture 类型 '{architecture}' 不是合法的完整 C# 类型名。", "ArchitectureType"));
            }

            if (!config.IsComponent && !EditorNaming.TryNormalizeLevel(config.Level, out _))
                diagnostics.Add(Error("OBFD009", $"UI 层级 '{config.Level}' 无效；仅支持 Scene、Common 或 Overlay。", "Level"));

            if (!UISetupPaths.TryNormalizeModuleRelative(config.ScriptDirectory, "脚本输出目录", out _, out var dirError))
                diagnostics.Add(Error("OBFD010", dirError ?? "脚本输出目录无效。", "ScriptDirectory"));

            var bindings = config.Bindings ?? new List<GodotDesignerBindingEntry>();
            if (bindings.Count == 0)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Info,
                    "OBFD011",
                    "当前没有配置任何控件绑定，将生成空的 View/Window 骨架。"));
                return diagnostics;
            }

            var nodeFields = new Dictionary<string, string>(StringComparer.Ordinal);
            var fieldNodes = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenNodeTargets = new Dictionary<string, int>(StringComparer.Ordinal);
            var commandNodes = new HashSet<string>(StringComparer.Ordinal);
            var defaultDataNodes = new HashSet<string>(StringComparer.Ordinal);
            var dataInteractableTargets = new Dictionary<string, (int Index, string Target)>(StringComparer.Ordinal);
            var dataPropertyTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            var twoWayWriters = new Dictionary<string, string>(StringComparer.Ordinal);
            var ns = (config.Namespace ?? string.Empty).Trim();

            for (var index = 0; index < bindings.Count; index++)
            {
                var entry = bindings[index];
                var label = string.IsNullOrWhiteSpace(entry?.NodePath) ? $"绑定 #{index + 1}" : entry!.NodePath.Trim();
                if (entry == null)
                {
                    diagnostics.Add(Error("OBFD101", "绑定条目为空。", label, bindingIndex: index));
                    continue;
                }

                var nodePath = (entry.NodePath ?? string.Empty).Trim();
                if (nodePath.Length == 0 || nodePath.StartsWith("/", StringComparison.Ordinal))
                {
                    diagnostics.Add(Error("OBFD102", "节点路径不能为空，且必须是相对于 Window 根节点的路径。", label, nodePath, index));
                    continue;
                }

                var targetLabel = entry.HasExplicitTarget ? $"{nodePath}#{entry.Target!.Trim()}" : nodePath;
                if (!Enum.IsDefined(typeof(GodotDesignerBindingKind), entry.Kind) ||
                    !Enum.IsDefined(typeof(GodotDesignerBindMode), entry.Mode))
                {
                    diagnostics.Add(Error("OBFD122", $"节点 '{nodePath}' 的绑定类型或模式无效。", targetLabel, nodePath, index));
                    continue;
                }

                var isBuiltIn = GodotDesignerControlCatalog.TryGet(entry.ControlType, out var spec);
                var isExplicitControl = entry.Kind == GodotDesignerBindingKind.Data &&
                                        entry.HasExplicitTarget &&
                                        GodotDesignerControlCatalog.IsValidExplicitControlType(entry.ControlType) &&
                                        entry.ControlType != "AUIComponent";
                if (!isBuiltIn && !isExplicitControl)
                {
                    diagnostics.Add(Error("OBFD104", $"不支持的控件类型 '{entry.ControlType}'。", targetLabel, nodePath, index));
                    continue;
                }

                if (sceneNodes != null)
                {
                    if (!sceneNodes.TryGetValue(nodePath, out var actual))
                    {
                        diagnostics.Add(Error("OBFD105", $"场景中找不到节点 '{nodePath}'（可能已被删除或重命名）。", targetLabel, nodePath, index));
                    }
                    else if (!string.Equals(actual.ControlType, entry.ControlType, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD106",
                            $"节点 '{nodePath}' 的实际类型为 '{actual.ControlType}'，与配置类型 '{entry.ControlType}' 不一致。",
                            targetLabel, nodePath, index));
                    }
                }

                var fieldName = (entry.FieldName ?? string.Empty).Trim();
                if (!EditorNaming.IsValidIdentifier(fieldName))
                {
                    diagnostics.Add(Error("OBFD107", $"字段名 '{fieldName}' 不是合法的 C# 标识符。", targetLabel, nodePath, index));
                }
                else
                {
                    if (nodeFields.TryGetValue(nodePath, out var existingNodeField) &&
                        !string.Equals(existingNodeField, fieldName, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD108",
                            $"同一节点 '{nodePath}' 的多条绑定必须使用相同的字段名（'{existingNodeField}' 与 '{fieldName}'）。",
                            targetLabel, nodePath, index));
                    }
                    else
                    {
                        nodeFields[nodePath] = fieldName;
                    }

                    if (fieldNodes.TryGetValue(fieldName, out var firstPath) &&
                        !string.Equals(firstPath, nodePath, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD108", $"字段名 '{fieldName}' 与 '{firstPath}' 重复。请修改字段名或忽略候选。",
                            targetLabel, nodePath, index));
                    }
                    else
                    {
                        fieldNodes[fieldName] = nodePath;
                    }
                }

                if (entry.Kind == GodotDesignerBindingKind.Component || entry.ControlType == "AUIComponent")
                {
                    if (entry.Kind != GodotDesignerBindingKind.Component || entry.ControlType != "AUIComponent" ||
                        entry.Mode != GodotDesignerBindMode.OneWay || entry.HasAnyTransformOrFormat ||
                        entry.HasExplicitTarget || !string.IsNullOrEmpty(entry.MemberName) ||
                        entry.IsAsync || entry.AllowConcurrentExecutions || !entry.CancelOnClose ||
                        !string.IsNullOrEmpty(entry.CommandParameterType) ||
                        !string.IsNullOrEmpty(entry.CanExecute) || (entry.CanExecuteDependsOn?.Count ?? 0) > 0)
                    {
                        diagnostics.Add(Error("OBFD121", "子组件只支持原生组件引用。", nodePath, nodePath, index));
                    }
                    var compKey = nodePath + "\0@component";
                    if (!seenNodeTargets.TryAdd(compKey, index))
                        diagnostics.Add(Error("OBFD103", $"节点 '{nodePath}' 存在重复的子组件引用。", nodePath, nodePath, index));
                    continue;
                }

                var memberName = (entry.MemberName ?? string.Empty).Trim();
                if (entry.Kind == GodotDesignerBindingKind.Command)
                {
                    if (!isBuiltIn || !spec.SupportsCommand)
                        diagnostics.Add(Error("OBFD109", $"控件类型 '{entry.ControlType}' 不支持命令绑定。", nodePath, nodePath, index));
                    if (!GodotDesignerCdeRules.TryResolveCommandNames(memberName, out _, out _))
                        diagnostics.Add(Error("OBFD110", $"命令名称 '{memberName}' 无效；请输入如 'Submit' 或 'SubmitCommand'。", nodePath, nodePath, index));
                    if (entry.Mode == GodotDesignerBindMode.TwoWay)
                        diagnostics.Add(Error("OBFD111", $"命令绑定 '{memberName}' 不支持 TwoWay 模式。", nodePath, nodePath, index));
                    if (entry.HasAnyTransformOrFormat || entry.HasExplicitTarget)
                        diagnostics.Add(Error("OBFD112", $"命令绑定 '{memberName}' 不支持 Target、Format 或转换选项。", nodePath, nodePath, index));

                    var cmdKey = nodePath + "\0@command";
                    if (!seenNodeTargets.TryAdd(cmdKey, index))
                        diagnostics.Add(Error("OBFD103", $"节点 '{nodePath}' 存在重复的命令绑定。", nodePath, nodePath, index));

                    commandNodes.Add(nodePath);
                    if (defaultDataNodes.Contains(nodePath))
                    {
                        diagnostics.Add(Error("OBFD103",
                            $"节点 '{nodePath}' 不能同时配置默认 [UIBindData]（无 Target）和 [UIBindCommand]；请为数据绑定指定显式 Target 或拆分为不同控件。",
                            targetLabel, nodePath, index));
                    }
                    if (dataInteractableTargets.TryGetValue(nodePath, out var conflictTarget))
                    {
                        diagnostics.Add(Error("OBFD103",
                            $"节点 '{nodePath}' 的目标 '{conflictTarget.Target}' 已被 [UIBindCommand] 的可交互状态控制，不能同时绑定数据。",
                            targetLabel, nodePath, index));
                    }

                    ValidateCommandOptions(entry, spec, isBuiltIn, nodePath, index, diagnostics);
                    continue;
                }

                // Data binding
                var hasExplicitTarget = entry.HasExplicitTarget;
                var explicitTarget = hasExplicitTarget ? entry.Target!.Trim() : null;
                if (hasExplicitTarget && !EditorNaming.IsValidIdentifier(explicitTarget))
                {
                    diagnostics.Add(Error("OBFD123", $"目标属性名 '{explicitTarget}' 不是合法的 C# 标识符。", targetLabel, nodePath, index));
                    continue;
                }

                if (!hasExplicitTarget && (!isBuiltIn || !spec.SupportsData))
                {
                    diagnostics.Add(Error("OBFD113",
                        $"控件类型 '{entry.ControlType}' 不支持默认数据绑定，请指定显式 Target 或改用 Command 绑定。",
                        targetLabel, nodePath, index));
                    continue;
                }

                var effectiveKey = entry.EffectiveTargetKey(isBuiltIn ? spec : null);
                var dupKey = nodePath + "\0" + effectiveKey;
                if (!seenNodeTargets.TryAdd(dupKey, index))
                {
                    diagnostics.Add(Error("OBFD103",
                        hasExplicitTarget
                            ? $"节点 '{nodePath}' 的目标 '{explicitTarget}' 存在重复绑定。"
                            : $"节点 '{nodePath}' 存在重复的默认绑定（可通过显式 Target 绑定其他属性）。",
                        targetLabel, nodePath, index));
                }

                if (!hasExplicitTarget)
                {
                    defaultDataNodes.Add(nodePath);
                    if (commandNodes.Contains(nodePath))
                    {
                        diagnostics.Add(Error("OBFD103",
                            $"节点 '{nodePath}' 不能同时配置默认 [UIBindData]（无 Target）和 [UIBindCommand]；请为数据绑定指定显式 Target 或拆分为不同控件。",
                            targetLabel, nodePath, index));
                    }
                }
                else if (isBuiltIn && spec.InteractableTarget != null &&
                    string.Equals(effectiveKey, spec.InteractableTarget, StringComparison.Ordinal))
                {
                    dataInteractableTargets[nodePath] = (index, effectiveKey);
                    if (commandNodes.Contains(nodePath))
                    {
                        diagnostics.Add(Error("OBFD103",
                            $"节点 '{nodePath}' 的目标 '{effectiveKey}' 已被 [UIBindCommand] 的可交互状态控制，不能同时绑定数据。",
                            targetLabel, nodePath, index));
                    }
                }

                if (memberName.IndexOf('.') >= 0)
                {
                    var segments = memberName.Split('.');
                    if (segments.Length < 2 || Array.Exists(segments, s => s.Length == 0 || !EditorNaming.IsValidIdentifier(s)))
                    {
                        diagnostics.Add(Error("OBFD128",
                            $"嵌套属性路径 '{memberName}' 无效；每段必须是非空的合法 C# 标识符（例如 'SelectedItem.Price'）。",
                            targetLabel, nodePath, index));
                        continue;
                    }
                }
                else if (!GodotDesignerCdeRules.TryBuildBackingFieldName(memberName, out _, out var propertyError))
                {
                    diagnostics.Add(Error("OBFD114", propertyError ?? $"属性名 '{memberName}' 无效。", targetLabel, nodePath, index));
                    continue;
                }

                var rawDataType = (entry.DataType ?? string.Empty).Trim();
                if (!GodotDesignerControlCatalog.IsValidDataTypeSyntax(rawDataType))
                {
                    diagnostics.Add(Error("OBFD116", $"不支持或无效的数据类型 '{entry.DataType}'。", targetLabel, nodePath, index));
                    continue;
                }
                var dataType = ViewDeclarations.NormalizeTypeName(rawDataType);

                var supportsTwoWay = isBuiltIn && spec.SupportsTwoWay &&
                    (!hasExplicitTarget || string.Equals(explicitTarget, spec.DefaultTarget, StringComparison.Ordinal));
                if (entry.Mode == GodotDesignerBindMode.TwoWay && !supportsTwoWay)
                {
                    diagnostics.Add(Error("OBFD115",
                        hasExplicitTarget
                            ? $"目标 '{entry.ControlType}.{explicitTarget}' 不支持 TwoWay 绑定，请改用 OneWay。"
                            : $"只读控件 '{entry.ControlType}' 不支持 TwoWay 绑定，请改用 OneWay。",
                        targetLabel, nodePath, index));
                }

                if (!ValidateFormat(entry.Format, targetLabel, nodePath, index, diagnostics))
                    continue;

                if (!ValidateTransforms(entry, spec, isBuiltIn, ns, dataType, explicitTarget, targetLabel, nodePath, index, diagnostics))
                    continue;

                var hasFormat = !string.IsNullOrEmpty(entry.Format);
                var hasDisplayTransform = entry.HasDisplayTransform;
                if (!hasExplicitTarget)
                {
                    if (!hasDisplayTransform)
                    {
                        if (!GodotDesignerControlCatalog.IsSupportedDataType(dataType))
                        {
                            diagnostics.Add(Error("OBFD116",
                                $"默认绑定需要内置数据类型（{string.Join(", ", GodotDesignerControlCatalog.AllDataTypes)}），当前为 '{dataType}'；请配置 Converter、Map 或显式 Target。",
                                targetLabel, nodePath, index));
                            continue;
                        }
                        if (Array.IndexOf(spec.SupportedDataTypes, dataType) < 0)
                        {
                            diagnostics.Add(Error("OBFD117",
                                $"控件 '{entry.ControlType}' 不支持绑定数据类型 '{dataType}'（允许: {string.Join(", ", spec.SupportedDataTypes)}）。",
                                targetLabel, nodePath, index));
                        }
                        if (hasFormat && spec.ControlType is "CheckBox" or "CheckButton" or "HSlider" or "VSlider")
                        {
                            diagnostics.Add(Error("OBFD117",
                                $"控件 '{entry.ControlType}' 默认目标无法接收 Format 生成的字符串。",
                                targetLabel, nodePath, index));
                        }
                    }
                }
                else if (GodotDesignerControlCatalog.TryGetKnownTargetType(entry.ControlType, explicitTarget!, out var knownTargetType))
                {
                    if (hasFormat && !GodotDesignerControlCatalog.IsImplicitlyAssignable("string", knownTargetType))
                    {
                        diagnostics.Add(Error("OBFD117",
                            $"目标 '{entry.ControlType}.{explicitTarget}'（{knownTargetType}）无法接收 Format 生成的字符串。",
                            targetLabel, nodePath, index));
                    }
                    else if (!hasFormat && !hasDisplayTransform &&
                             !GodotDesignerControlCatalog.IsImplicitlyAssignable(dataType, knownTargetType))
                    {
                        diagnostics.Add(Error("OBFD117",
                            $"目标 '{entry.ControlType}.{explicitTarget}'（{knownTargetType}）无法直接接收 '{dataType}'，请配置 Converter、Map 或 Format。",
                            targetLabel, nodePath, index));
                    }
                }

                if (entry.Mode == GodotDesignerBindMode.TwoWay && !entry.HasConvertBack && !entry.HasDisplayTransform &&
                    isBuiltIn && Array.IndexOf(spec.SupportedTwoWayTypes, dataType) < 0)
                {
                    diagnostics.Add(Error("OBFD118",
                        $"控件 '{entry.ControlType}' 不支持以 TwoWay 模式写入 '{dataType}'（允许: {string.Join(", ", spec.SupportedTwoWayTypes)}），请配置 ConvertBack。",
                        targetLabel, nodePath, index));
                }

                if (dataPropertyTypes.TryGetValue(memberName, out var existingType))
                {
                    if (!string.Equals(existingType, dataType, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD119",
                            $"属性 '{memberName}' 同时被绑定为 '{existingType}' 和 '{dataType}'，数据类型冲突。",
                            targetLabel, nodePath, index));
                    }
                }
                else
                {
                    dataPropertyTypes.Add(memberName, dataType);
                }

                if (entry.Mode == GodotDesignerBindMode.TwoWay)
                {
                    if (twoWayWriters.TryGetValue(memberName, out var existingWriter))
                    {
                        diagnostics.Add(Error("OBFD120",
                            $"属性 '{memberName}' 存在多个 TwoWay 写入控件（'{existingWriter}' 与 '{targetLabel}'）；每个属性最多允许一个 TwoWay 绑定。",
                            targetLabel, nodePath, index));
                    }
                    else
                    {
                        twoWayWriters.Add(memberName, targetLabel);
                    }
                }
            }

            return diagnostics;
        }

        private static bool ValidateFormat(string? format, string targetLabel, string nodePath, int index,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            if (string.IsNullOrEmpty(format))
                return true;
            try
            {
                // Strip escaped literal brace pairs before validating placeholder indices.
                var unescaped = format!.Replace("{{", string.Empty).Replace("}}", string.Empty);
                var matches = FormatPlaceholder.Matches(unescaped);
                foreach (Match match in matches)
                {
                    if (int.TryParse(match.Groups[1].Value, out var argIndex) && argIndex != 0)
                    {
                        diagnostics.Add(Error("OBFD117",
                            $"Format '{format}' 引用了无效占位符 '{{{argIndex}}}'，单值绑定仅支持 '{{0}}'。",
                            targetLabel, nodePath, index));
                        return false;
                    }
                }
                _ = string.Format(format!, string.Empty);
                return true;
            }
            catch (FormatException ex)
            {
                diagnostics.Add(Error("OBFD117", $"Format '{format}' 语法无效：{ex.Message}", targetLabel, nodePath, index));
                return false;
            }
        }

        private static bool ValidateTransforms(
            GodotDesignerBindingEntry entry,
            GodotDesignerControlSpec? spec,
            bool isBuiltIn,
            string ns,
            string dataType,
            string? explicitTarget,
            string targetLabel,
            string nodePath,
            int index,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            var hasBoolMap = entry.HasBoolMap;
            var hasEnumMap = entry.HasEnumMap;
            var hasConverter = entry.HasConverter;
            var hasConvertBack = entry.HasConvertBack;
            var hasConverterType = entry.HasConverterType;
            var hasFormat = !string.IsNullOrEmpty(entry.Format);

            if (hasConverter && !EditorNaming.IsValidIdentifier(entry.Converter!.Trim()))
            {
                diagnostics.Add(Error("OBFD125", $"Converter 方法名 '{entry.Converter}' 不是合法的 C# 标识符。", targetLabel, nodePath, index));
                return false;
            }
            if (hasConvertBack && !EditorNaming.IsValidIdentifier(entry.ConvertBack!.Trim()))
            {
                diagnostics.Add(Error("OBFD125", $"ConvertBack 方法名 '{entry.ConvertBack}' 不是合法的 C# 标识符。", targetLabel, nodePath, index));
                return false;
            }
            if (hasConverterType)
            {
                var convType = entry.ConverterType!.Trim().Replace("global::", string.Empty);
                if (!EditorNaming.IsValidQualifiedName(convType))
                {
                    diagnostics.Add(Error("OBFD125", $"ConverterType '{entry.ConverterType}' 不是合法的非泛型具体类型名。", targetLabel, nodePath, index));
                    return false;
                }
                if (!hasConverter && !hasConvertBack)
                {
                    diagnostics.Add(Error("OBFD125", "指定了 ConverterType，但未配置 Converter 或 ConvertBack。", targetLabel, nodePath, index));
                    return false;
                }
            }
            if (hasConvertBack && entry.Mode != GodotDesignerBindMode.TwoWay)
            {
                diagnostics.Add(Error("OBFD125", "ConvertBack 仅适用于 TwoWay 绑定。", targetLabel, nodePath, index));
                return false;
            }
            if (hasConverter && (entry.Invert || hasBoolMap || hasEnumMap))
            {
                diagnostics.Add(Error("OBFD124", "Converter 不能与 Invert、TrueValue/FalseValue 或 Map 同时使用。", targetLabel, nodePath, index));
                return false;
            }
            if (hasEnumMap && (entry.Invert || hasBoolMap))
            {
                diagnostics.Add(Error("OBFD124", "Map 不能与 Invert 或 TrueValue/FalseValue 同时使用。", targetLabel, nodePath, index));
                return false;
            }
            if (entry.DefaultValue != null && !hasEnumMap && !hasBoolMap)
            {
                diagnostics.Add(Error("OBFD124", "DefaultValue 仅能与 Map 或 TrueValue/FalseValue 配合使用。", targetLabel, nodePath, index));
                return false;
            }
            if (entry.Mode == GodotDesignerBindMode.TwoWay)
            {
                if (!hasConvertBack && (hasBoolMap || hasEnumMap || hasConverter))
                {
                    diagnostics.Add(Error("OBFD115", "TwoWay 绑定使用转换或映射时必须提供 ConvertBack，或改用 OneWay。", targetLabel, nodePath, index));
                    return false;
                }
                if (!hasConvertBack && entry.Invert &&
                    (!isBuiltIn || !(spec!.ControlType is "CheckBox" or "CheckButton") || dataType != "bool"))
                {
                    diagnostics.Add(Error("OBFD115", "TwoWay + Invert 仅支持 CheckBox/CheckButton 绑定 bool 属性。", targetLabel, nodePath, index));
                    return false;
                }
            }

            var expectedTargetType = GodotDesignerControlCatalog.ExpectedTargetType(entry, spec, isBuiltIn);

            var valueTargetType = hasFormat ? "object" : expectedTargetType;
            if (hasFormat && expectedTargetType != null && !GodotDesignerControlCatalog.IsImplicitlyAssignable("string", expectedTargetType))
            {
                diagnostics.Add(Error("OBFD117", $"目标类型 '{expectedTargetType}' 无法接收 Format 生成的字符串。", targetLabel, nodePath, index));
                return false;
            }

            if (hasBoolMap)
            {
                var underlying = GodotDesignerControlCatalog.UnwrapNullable(dataType);
                var isNullable = GodotDesignerControlCatalog.IsNullableDataType(dataType);
                if (underlying != "bool")
                {
                    diagnostics.Add(Error("OBFD124", $"TrueValue/FalseValue 需要 bool 或 bool? 属性，当前为 '{dataType}'。", targetLabel, nodePath, index));
                    return false;
                }
                if (entry.DefaultValue != null && !isNullable)
                {
                    diagnostics.Add(Error("OBFD124", "TrueValue/FalseValue 的 DefaultValue 仅适用于 bool? 属性。", targetLabel, nodePath, index));
                    return false;
                }
                if (!ValidateConstant(entry.TrueValue, valueTargetType, "TrueValue", targetLabel, nodePath, index, diagnostics) ||
                    !ValidateConstant(entry.FalseValue, valueTargetType, "FalseValue", targetLabel, nodePath, index, diagnostics) ||
                    !ValidateConstant(entry.DefaultValue, valueTargetType, "DefaultValue", targetLabel, nodePath, index, diagnostics))
                    return false;
            }
            else if (hasEnumMap)
            {
                var underlying = GodotDesignerControlCatalog.UnwrapNullable(dataType);
                var isNullable = GodotDesignerControlCatalog.IsNullableDataType(dataType);
                if (GodotDesignerControlCatalog.IsPrimitiveType(underlying))
                {
                    diagnostics.Add(Error("OBFD124", $"Map 需要枚举属性，当前为 '{dataType}'。", targetLabel, nodePath, index));
                    return false;
                }
                var expectedEnumFull = ns.Length > 0 && underlying.IndexOf('.') < 0 ? ns + "." + underlying : underlying;
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var seenNull = false;
                for (var i = 0; i < entry.Map!.Count; i++)
                {
                    var item = entry.Map[i];
                    if (item == null || item.Value == null)
                    {
                        diagnostics.Add(Error("OBFD124", $"Map 第 {i + 1} 项为空。", targetLabel, nodePath, index));
                        return false;
                    }
                    if (item.Key == null || item.Key.Kind == GodotDesignerConstantKind.Null)
                    {
                        if (!isNullable)
                        {
                            diagnostics.Add(Error("OBFD124", $"Map 包含 null 键，但属性 '{entry.MemberName}' 不是可空枚举 '{dataType}'。", targetLabel, nodePath, index));
                            return false;
                        }
                        if (seenNull)
                        {
                            diagnostics.Add(Error("OBFD124", "Map 包含重复的 null 键。", targetLabel, nodePath, index));
                            return false;
                        }
                        seenNull = true;
                    }
                    else
                    {
                        if (item.Key.Kind != GodotDesignerConstantKind.Enum)
                        {
                            diagnostics.Add(Error("OBFD124", $"Map 第 {i + 1} 项的键必须是枚举常量或 null。", targetLabel, nodePath, index));
                            return false;
                        }
                        if (!item.Key.TryFormatLiteral(out _, out var keyErr))
                        {
                            diagnostics.Add(Error("OBFD124", keyErr ?? "Map 键无效。", targetLabel, nodePath, index));
                            return false;
                        }
                        var keyType = (item.Key.EnumType ?? string.Empty).Trim().Replace("global::", string.Empty);
                        var keyMatch = string.Equals(keyType, underlying, StringComparison.Ordinal) ||
                                       string.Equals(keyType, expectedEnumFull, StringComparison.Ordinal);
                        if (!keyMatch)
                        {
                            diagnostics.Add(Error("OBFD124",
                                $"Map 第 {i + 1} 项键类型 '{keyType}' 与属性枚举类型 '{dataType}' 不匹配。",
                                targetLabel, nodePath, index));
                            return false;
                        }
                        if (!seenKeys.Add(item.Key.Value.Trim()))
                        {
                            diagnostics.Add(Error("OBFD124", $"Map 包含重复枚举键 '{item.Key.Value}'。", targetLabel, nodePath, index));
                            return false;
                        }
                    }
                    if (!ValidateConstant(item.Value, valueTargetType, $"Map[{i}].Value", targetLabel, nodePath, index, diagnostics))
                        return false;
                }
                if (!ValidateConstant(entry.DefaultValue, valueTargetType, "DefaultValue", targetLabel, nodePath, index, diagnostics))
                    return false;
            }
            else if (entry.Invert)
            {
                if (dataType != "bool")
                {
                    diagnostics.Add(Error("OBFD124", $"Invert 需要 bool 属性，当前为 '{dataType}'。", targetLabel, nodePath, index));
                    return false;
                }
                if (!hasFormat && expectedTargetType != null && expectedTargetType != "string" &&
                    !GodotDesignerControlCatalog.IsImplicitlyAssignable("bool", expectedTargetType))
                {
                    diagnostics.Add(Error("OBFD124", $"目标类型 '{expectedTargetType}' 无法接收 Invert 生成的 bool。", targetLabel, nodePath, index));
                    return false;
                }
            }

            return true;
        }

        private static bool ValidateConstant(
            GodotDesignerConstant? constant,
            string? expectedTargetType,
            string label,
            string targetLabel,
            string nodePath,
            int index,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            if (constant == null)
                return true;
            if (!constant.TryFormatLiteral(out _, out var error))
            {
                diagnostics.Add(Error("OBFD124", $"{label}: {error}", targetLabel, nodePath, index));
                return false;
            }
            if (expectedTargetType != null && expectedTargetType != "object")
            {
                if (constant.Kind == GodotDesignerConstantKind.Null)
                {
                    if (expectedTargetType != "string" && !expectedTargetType.EndsWith("?", StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD124",
                            $"{label} 不能为 null（目标类型为 '{expectedTargetType}'）。",
                            targetLabel, nodePath, index));
                        return false;
                    }
                }
                else if (!GodotDesignerControlCatalog.IsImplicitlyAssignable(constant.ClrTypeName, expectedTargetType))
                {
                    diagnostics.Add(Error("OBFD124",
                        $"{label} 的类型 '{constant.ClrTypeName}' 无法赋值给目标类型 '{expectedTargetType}'。",
                        targetLabel, nodePath, index));
                    return false;
                }
            }
            return true;
        }

        private static void ValidateCommandOptions(
            GodotDesignerBindingEntry entry,
            GodotDesignerControlSpec? spec,
            bool isBuiltIn,
            string nodePath,
            int index,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            if (!string.IsNullOrWhiteSpace(entry.CommandParameterType))
            {
                var paramType = ViewDeclarations.NormalizeTypeName(entry.CommandParameterType!.Trim());
                if (!GodotDesignerControlCatalog.IsValidDataTypeSyntax(paramType))
                {
                    diagnostics.Add(Error("OBFD126", $"命令参数类型 '{entry.CommandParameterType}' 无效。", nodePath, nodePath, index));
                }
                else if (isBuiltIn && !GodotDesignerControlCatalog.SupportsCommandEventValue(spec!))
                {
                    diagnostics.Add(Error("OBFD126",
                        $"控件 '{entry.ControlType}' 的命令事件不携带参数，不能配置命令参数 '{paramType}'。",
                        nodePath, nodePath, index));
                }
                else if (isBuiltIn && !GodotDesignerControlCatalog.IsCommandParameterSupported(spec!, paramType))
                {
                    diagnostics.Add(Error("OBFD126",
                        $"控件 '{entry.ControlType}' 不支持将事件值转换为命令参数类型 '{paramType}'。",
                        nodePath, nodePath, index));
                }
            }

            if (!string.IsNullOrWhiteSpace(entry.CanExecute) && !EditorNaming.IsValidIdentifier(entry.CanExecute!.Trim()))
                diagnostics.Add(Error("OBFD127", $"CanExecute 方法名 '{entry.CanExecute}' 不是合法的 C# 标识符。", nodePath, nodePath, index));

            if (entry.CanExecuteDependsOn != null)
            {
                foreach (var dep in entry.CanExecuteDependsOn)
                {
                    if (!EditorNaming.IsValidIdentifier(dep))
                        diagnostics.Add(Error("OBFD127", $"CanExecute 依赖属性 '{dep}' 不是合法的 C# 标识符。", nodePath, nodePath, index));
                }
            }

            if (!entry.IsAsync && (entry.AllowConcurrentExecutions || !entry.CancelOnClose))
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Warning,
                    "OBFD127",
                    $"同步命令 '{entry.MemberName}' 会忽略 AllowConcurrentExecutions / CancelOnClose 选项。",
                    nodePath, nodePath, index));
            }
        }

        public static bool HasErrors(IReadOnlyList<GodotDesignerDiagnostic> diagnostics)
        {
            for (var i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].IsError)
                    return true;
            }
            return false;
        }

        private static GodotDesignerDiagnostic Error(string code, string message, string target = "", string? nodePath = null, int bindingIndex = -1) =>
            new(GodotDesignerSeverity.Error, code, message, target, nodePath, bindingIndex);
    }
}
#endif
