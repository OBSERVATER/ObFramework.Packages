#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal static class GodotDesignerValidator
    {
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
                diagnostics.Add(Error("OBFD005", $"View 名称与 Window 名称不能相同或仅大小写不同。", "WindowName"));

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

            var seenFields = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenNodePaths = new HashSet<string>(StringComparer.Ordinal);
            var dataPropertyTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            var twoWayWriters = new Dictionary<string, string>(StringComparer.Ordinal);

            for (var index = 0; index < bindings.Count; index++)
            {
                var entry = bindings[index];
                var label = string.IsNullOrWhiteSpace(entry?.NodePath) ? $"绑定 #{index + 1}" : entry!.NodePath;
                if (entry == null)
                {
                    diagnostics.Add(Error("OBFD101", "绑定条目为空。", label));
                    continue;
                }

                var nodePath = (entry.NodePath ?? string.Empty).Trim();
                if (nodePath.Length == 0 || nodePath.StartsWith("/", StringComparison.Ordinal))
                {
                    diagnostics.Add(Error("OBFD102", "节点路径不能为空，且必须是相对于 Window 根节点的路径。", label));
                    continue;
                }

                if (!seenNodePaths.Add(nodePath))
                    diagnostics.Add(Error("OBFD103", $"节点 '{nodePath}' 存在重复绑定（当前版本每个控件仅支持一条绑定）。", nodePath));

                if (!GodotDesignerControlCatalog.TryGet(entry.ControlType, out var spec))
                {
                    diagnostics.Add(Error("OBFD104", $"不支持的控件类型 '{entry.ControlType}'。", nodePath));
                    continue;
                }

                if (sceneNodes != null)
                {
                    if (!sceneNodes.TryGetValue(nodePath, out var actual))
                    {
                        diagnostics.Add(Error("OBFD105", $"场景中找不到节点 '{nodePath}'（可能已被删除或重命名）。", nodePath));
                    }
                    else if (!string.Equals(actual.ControlType, entry.ControlType, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD106",
                            $"节点 '{nodePath}' 的实际类型为 '{actual.ControlType}'，与配置类型 '{entry.ControlType}' 不一致。",
                            nodePath));
                    }
                }

                var fieldName = (entry.FieldName ?? string.Empty).Trim();
                if (!EditorNaming.IsValidIdentifier(fieldName))
                    diagnostics.Add(Error("OBFD107", $"字段名 '{fieldName}' 不是合法的 C# 标识符。", nodePath));
                else if (seenFields.TryGetValue(fieldName, out var firstPath))
                    diagnostics.Add(Error("OBFD108", $"字段名 '{fieldName}' 与 '{firstPath}' 重复。请修改字段名或忽略候选。", nodePath));
                else
                    seenFields.Add(fieldName, nodePath);

                if (!Enum.IsDefined(typeof(GodotDesignerBindingKind), entry.Kind) ||
                    !Enum.IsDefined(typeof(GodotDesignerBindMode), entry.Mode))
                {
                    diagnostics.Add(Error("OBFD122", $"节点 '{nodePath}' 的绑定类型或模式无效。", nodePath));
                    continue;
                }

                if (entry.Kind == GodotDesignerBindingKind.Component || entry.ControlType == "AUIComponent")
                {
                    if (entry.Kind != GodotDesignerBindingKind.Component || entry.ControlType != "AUIComponent" ||
                        entry.Mode != GodotDesignerBindMode.OneWay || !string.IsNullOrEmpty(entry.Format) ||
                        !string.IsNullOrEmpty(entry.MemberName))
                        diagnostics.Add(Error("OBFD121", "子组件只支持原生组件引用。", nodePath));
                    continue;
                }

                var memberName = (entry.MemberName ?? string.Empty).Trim();
                if (entry.Kind == GodotDesignerBindingKind.Command)
                {
                    if (!spec.SupportsCommand)
                        diagnostics.Add(Error("OBFD109", $"控件类型 '{entry.ControlType}' 不支持命令绑定。", nodePath));
                    if (!GodotDesignerCdeRules.TryResolveCommandNames(memberName, out _, out _))
                        diagnostics.Add(Error("OBFD110", $"命令名称 '{memberName}' 无效；请输入如 'Submit' 或 'SubmitCommand'。", nodePath));
                    if (entry.Mode == GodotDesignerBindMode.TwoWay)
                        diagnostics.Add(Error("OBFD111", $"命令绑定 '{memberName}' 不支持 TwoWay 模式。", nodePath));
                    if (!string.IsNullOrEmpty(entry.Format))
                        diagnostics.Add(Error("OBFD112", $"命令绑定 '{memberName}' 不支持 Format。", nodePath));
                    continue;
                }

                if (!spec.SupportsData)
                {
                    diagnostics.Add(Error("OBFD113", $"控件类型 '{entry.ControlType}' 不支持数据绑定，请改用 Command 绑定。", nodePath));
                    continue;
                }

                if (!GodotDesignerCdeRules.TryBuildBackingFieldName(memberName, out _, out var propertyError))
                {
                    diagnostics.Add(Error("OBFD114", propertyError ?? $"属性名 '{memberName}' 无效。", nodePath));
                    continue;
                }

                if (entry.Mode == GodotDesignerBindMode.TwoWay && !spec.SupportsTwoWay)
                    diagnostics.Add(Error("OBFD115", $"只读控件 '{entry.ControlType}' 不支持 TwoWay 绑定，请改用 OneWay。", nodePath));

                if (!GodotDesignerControlCatalog.IsSupportedDataType(entry.DataType))
                {
                    diagnostics.Add(Error("OBFD116", $"不支持的数据类型 '{entry.DataType}'。", nodePath));
                    continue;
                }

                if (Array.IndexOf(spec.SupportedDataTypes, entry.DataType) < 0)
                {
                    diagnostics.Add(Error("OBFD117",
                        $"控件 '{entry.ControlType}' 不支持绑定数据类型 '{entry.DataType}'（允许: {string.Join(", ", spec.SupportedDataTypes)}）。",
                        nodePath));
                }
                else if (entry.Mode == GodotDesignerBindMode.TwoWay &&
                         Array.IndexOf(spec.SupportedTwoWayTypes, entry.DataType) < 0)
                {
                    diagnostics.Add(Error("OBFD118",
                        $"控件 '{entry.ControlType}' 不支持以 TwoWay 模式写入 '{entry.DataType}'（允许: {string.Join(", ", spec.SupportedTwoWayTypes)}）。",
                        nodePath));
                }

                if (dataPropertyTypes.TryGetValue(memberName, out var existingType))
                {
                    if (!string.Equals(existingType, entry.DataType, StringComparison.Ordinal))
                    {
                        diagnostics.Add(Error("OBFD119",
                            $"属性 '{memberName}' 同时被绑定为 '{existingType}' 和 '{entry.DataType}'，数据类型冲突。",
                            nodePath));
                    }
                }
                else
                {
                    dataPropertyTypes.Add(memberName, entry.DataType);
                }

                if (entry.Mode == GodotDesignerBindMode.TwoWay)
                {
                    if (twoWayWriters.TryGetValue(memberName, out var existingWriter))
                    {
                        diagnostics.Add(Error("OBFD120",
                            $"属性 '{memberName}' 存在多个 TwoWay 写入控件（'{existingWriter}' 与 '{nodePath}'）；每个属性最多允许一个 TwoWay 绑定。",
                            nodePath));
                    }
                    else
                    {
                        twoWayWriters.Add(memberName, nodePath);
                    }
                }
            }

            return diagnostics;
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

        private static GodotDesignerDiagnostic Error(string code, string message, string target = "") =>
            new(GodotDesignerSeverity.Error, code, message, target);
    }
}
#endif
