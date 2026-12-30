#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal enum GodotGeneratedFileRole
    {
        ViewManual,
        ViewGenerated,
        WindowManual,
        WindowGenerated,
    }

    internal sealed class GodotGeneratedFile
    {
        public GodotGeneratedFile(
            string relativePath,
            GodotGeneratedFileRole role,
            string content,
            bool isProtectedManual,
            bool isModified)
        {
            RelativePath = relativePath;
            Role = role;
            Content = content;
            IsProtectedManual = isProtectedManual;
            IsModified = isModified;
        }

        public string RelativePath { get; }
        public GodotGeneratedFileRole Role { get; }
        public string Content { get; }
        public bool IsProtectedManual { get; }
        public bool IsModified { get; }
    }

    internal sealed class GodotDesignerExistingSources
    {
        public string? ViewManualSource { get; set; }
        public string? ViewGeneratedSource { get; set; }
        public string? WindowManualSource { get; set; }
        public string? WindowGeneratedSource { get; set; }
        public string? ContractManualSource { get; set; }
        public IEnumerable<string> AdditionalSources { get; set; } = Array.Empty<string>();
    }

    internal sealed class GodotDesignerGenerationResult
    {
        public GodotDesignerGenerationResult(
            bool success,
            IReadOnlyList<GodotGeneratedFile> files,
            IReadOnlyList<GodotDesignerDiagnostic> diagnostics)
        {
            Success = success;
            Files = files;
            Diagnostics = diagnostics;
        }

        public Dictionary<string, ViewDeclarations.Member> Members { get; } = new(StringComparer.Ordinal);
        public bool Success { get; }
        public IReadOnlyList<GodotGeneratedFile> Files { get; }
        public IReadOnlyList<GodotDesignerDiagnostic> Diagnostics { get; }
    }

    /// <summary>
    /// Generates the 4-file Godot UI pair (<c>View.cs</c>, <c>View.g.cs</c>, <c>Window.cs</c>,
    /// <c>Window.g.cs</c>). Hand-written <c>.cs</c> files are created only when missing and are
    /// never overwritten. Generated <c>.g.cs</c> files target C# 9, emit zero Godot references in
    /// the View layer, and delegate reactive properties/commands/bindings to ObFramework's existing
    /// Roslyn generators (<c>CdeGenerator</c> and <c>ObFramework.Generator.Godot.ViewBindingGenerator</c>).
    /// </summary>
    internal static class GodotDesignerCodeGenerator
    {
        public static GodotDesignerGenerationResult Generate(
            GodotDesignerConfig config,
            string sceneResPath,
            GodotDesignerExistingSources? existing = null,
            IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo>? sceneNodes = null)
        {
            var diagnostics = GodotDesignerValidator.Validate(config, sceneNodes);
            if (GodotDesignerValidator.HasErrors(diagnostics))
                return new GodotDesignerGenerationResult(false, Array.Empty<GodotGeneratedFile>(), diagnostics);

            return GenerateValidated(config, sceneResPath, existing ?? new GodotDesignerExistingSources(), diagnostics);
        }

        internal static GodotDesignerGenerationResult GenerateValidated(
            GodotDesignerConfig config, string sceneResPath, GodotDesignerExistingSources existing,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            EditorNaming.TryNormalizeLevel(config.Level, out var level);
            UISetupPaths.TryNormalizeModuleRelative(config.ScriptDirectory, "脚本输出目录", out var scriptDir, out _);

            var ns = (config.Namespace ?? string.Empty).Trim();
            var viewName = config.ViewName.Trim();
            var windowName = config.WindowName.Trim();
            var contractName = string.IsNullOrWhiteSpace(config.ContractName)
                ? EditorNaming.DefaultContractName(viewName)
                : config.ContractName!.Trim();
            var architecture = (config.ArchitectureType ?? string.Empty).Trim();

            var viewManualPath = $"{scriptDir}/{viewName}.cs";
            var viewGenPath = $"{scriptDir}/{viewName}.g.cs";
            var windowManualPath = $"{scriptDir}/{windowName}.cs";
            var windowGenPath = $"{scriptDir}/{windowName}.g.cs";

            var plan = new GodotDesignerViewPlan(ns, viewName, windowName, contractName, existing, diagnostics);
            var previous = NormalizeLf(existing.ViewGeneratedSource);
            if (previous != null && previous != BuildViewGeneratedSource(ns, viewName, contractName,
                    plan.Previous.HasContract, plan.Properties, plan.Commands))
                diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD210",
                    $"无法确认 '{viewGenPath}' 是当前 View 的未修改生成文件。请检查重命名、接口或自定义代码。", viewGenPath));
            plan.Merge(config.Bindings, config.IsComponent);
            if (GodotDesignerValidator.HasErrors(diagnostics))
                return new GodotDesignerGenerationResult(false, Array.Empty<GodotGeneratedFile>(), diagnostics);

            var files = new List<GodotGeneratedFile>(4);

            // 1. Hand-written View file: create once, never overwrite.
            if (existing.ViewManualSource != null)
            {
                files.Add(new GodotGeneratedFile(viewManualPath, GodotGeneratedFileRole.ViewManual,
                    existing.ViewManualSource, isProtectedManual: true, isModified: false));
            }
            else
            {
                files.Add(new GodotGeneratedFile(viewManualPath, GodotGeneratedFileRole.ViewManual,
                    BuildViewManualTemplate(ns, viewName, plan.Commands.Where(m => !plan.View.Hooks.Contains("On" + m))), isProtectedManual: true, isModified: true));
            }

            // 2. Generated View declarations (zero Godot references, C# 9 compatible).
            if (plan.View.NonPartialContract)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Info,
                    "OBFD201",
                    $"检测到已有非 partial 接口 '{contractName}'，跳过 View.g.cs 中的接口声明。",
                    contractName));
            }

            var viewGenContent = BuildViewGeneratedSource(
                ns, viewName, contractName, !plan.View.NonPartialContract, plan.Properties, plan.Commands);
            var viewGenModified = !string.Equals(NormalizeLf(existing.ViewGeneratedSource), viewGenContent, StringComparison.Ordinal);
            files.Add(new GodotGeneratedFile(viewGenPath, GodotGeneratedFileRole.ViewGenerated,
                viewGenContent, isProtectedManual: false, isModified: viewGenModified));

            // 3. Hand-written Window shell (filename matches class name for Godot C# script attachment): create once, never overwrite.
            if (existing.WindowManualSource != null)
            {
                files.Add(new GodotGeneratedFile(windowManualPath, GodotGeneratedFileRole.WindowManual,
                    existing.WindowManualSource, isProtectedManual: true, isModified: false));
            }
            else
            {
                files.Add(new GodotGeneratedFile(windowManualPath, GodotGeneratedFileRole.WindowManual,
                    BuildWindowManualTemplate(ns, windowName, config.IsComponent), isProtectedManual: true, isModified: true));
            }

            // 4. Generated Window native references and binding attributes (C# 9 compatible).
            var manualWindowOverridesReady = plan.Window.OverridesReady;
            if (manualWindowOverridesReady)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Warning,
                    "OBFD202",
                    $"检测到 {windowName}.cs 已重写 _Ready()，已跳过在 {windowName}.g.cs 中生成 _Ready()；请在手写 _Ready() 中调用 ResolveBoundControls() 或改用 partial void OnWindowReady()。",
                    windowManualPath));
            }

            var windowGenContent = BuildWindowGeneratedSource(
                ns, viewName, windowName, contractName, architecture, level, sceneResPath,
                config.Bindings, config.IsComponent, emitReadyOverride: !manualWindowOverridesReady);
            var windowGenModified = !string.Equals(NormalizeLf(existing.WindowGeneratedSource), windowGenContent, StringComparison.Ordinal);
            files.Add(new GodotGeneratedFile(windowGenPath, GodotGeneratedFileRole.WindowGenerated,
                windowGenContent, isProtectedManual: false, isModified: windowGenModified));

            var result = new GodotDesignerGenerationResult(true, files, diagnostics);
            foreach (var pair in plan.Previous.Members.Concat(plan.View.Members))
                if (pair.Value.Readable) result.Members[pair.Key] = pair.Value;
            return result;
        }

        private static string BuildViewManualTemplate(string ns, string viewName, IEnumerable<string> methods)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using ObFramework.Plugins.UI;");
            sb.AppendLine();
            var indent = string.Empty;
            if (ns.Length > 0)
            {
                sb.Append("namespace ").AppendLine(ns);
                sb.AppendLine("{");
                indent = "    ";
            }
            sb.Append(indent).Append("public partial class ").Append(viewName).AppendLine(" : AUIView");
            sb.Append(indent).AppendLine("{");
            foreach (var method in methods)
                sb.Append(indent).Append("    partial void On").Append(method).AppendLine("() { }");
            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildWindowManualTemplate(string ns, string windowName, bool component)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using ObFramework.Plugins.Godot.UI;");
            sb.AppendLine();
            var indent = string.Empty;
            if (ns.Length > 0)
            {
                sb.Append("namespace ").AppendLine(ns);
                sb.AppendLine("{");
                indent = "    ";
            }
            sb.Append(indent).Append("public partial class ").Append(windowName).AppendLine(component ? " : AUIComponent" : " : AUIWindow");
            sb.Append(indent).AppendLine("{");
            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildViewGeneratedSource(
            string ns,
            string viewName,
            string contractName,
            bool emitContract,
            SortedDictionary<string, string> dataProperties,
            SortedSet<string> commands)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("// Generated by OBF UI Designer. Do not edit manually.");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            var indent = string.Empty;
            if (ns.Length > 0)
            {
                sb.Append("namespace ").AppendLine(ns);
                sb.AppendLine("{");
                indent = "    ";
            }

            var memberIndent = indent + "    ";
            if (emitContract)
            {
                sb.Append(indent).Append("public partial interface ").AppendLine(contractName);
                sb.Append(indent).AppendLine("{");
                sb.Append(indent).AppendLine("}");
                sb.AppendLine();
            }

            sb.Append(indent).Append("public partial class ").Append(viewName).AppendLine(" : global::ObFramework.Plugins.UI.AUIView");
            sb.Append(indent).AppendLine("{");

            var emittedAny = false;
            foreach (var pair in dataProperties)
            {
                var propertyName = pair.Key;
                var dataType = pair.Value;
                GodotDesignerCdeRules.TryBuildBackingFieldName(propertyName, out var fieldName, out _);

                if (emittedAny)
                    sb.AppendLine();
                sb.Append(memberIndent).AppendLine("[global::ObFramework.Plugins.UI.ObservablePropertyAttribute]");
                sb.Append(memberIndent).Append("private ").Append(dataType).Append(' ').Append(fieldName);
                var initializer = GodotDesignerControlCatalog.DefaultInitializer(dataType);
                if (initializer.Length > 0)
                    sb.Append(" = ").Append(initializer);
                sb.AppendLine(";");
                emittedAny = true;
            }

            foreach (var methodName in commands)
            {
                var hookName = "On" + methodName;
                if (emittedAny)
                    sb.AppendLine();
                sb.Append(memberIndent).AppendLine("[global::ObFramework.Plugins.UI.RelayCommandAttribute]");
                sb.Append(memberIndent).Append("private void ").Append(methodName).Append("() => ").Append(hookName).AppendLine("();");
                sb.Append(memberIndent).Append("partial void ").Append(hookName).AppendLine("();");
                emittedAny = true;
            }

            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildWindowGeneratedSource(
            string ns,
            string viewName,
            string windowName,
            string contractName,
            string architecture,
            string level,
            string sceneResPath,
            IReadOnlyList<GodotDesignerBindingEntry> bindings,
            bool component, bool emitReadyOverride)
        {
            var ordered = bindings
                .OrderBy(b => b.FieldName.Trim(), StringComparer.Ordinal)
                .ThenBy(b => b.NodePath.Trim(), StringComparer.Ordinal)
                .ToArray();

            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("// Generated by OBF UI Designer for Godot. Do not edit manually.");
            if (!string.IsNullOrWhiteSpace(sceneResPath))
                sb.Append("// Source scene: ").AppendLine(sceneResPath.Trim());
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            var indent = string.Empty;
            if (ns.Length > 0)
            {
                sb.Append("namespace ").AppendLine(ns);
                sb.AppendLine("{");
                indent = "    ";
            }

            var memberIndent = indent + "    ";
            var bodyIndent = memberIndent + "    ";

            sb.Append(indent)
                .Append("[global::ObFramework.Core.ViewBinding.BindViewAttribute(typeof(")
                .Append(viewName).Append("), typeof(").Append(contractName).AppendLine("))]");
            sb.Append(indent)
                .Append("public partial class ").Append(windowName)
                .Append(" : global::ObFramework.Plugins.Godot.UI.").Append(component ? "AUIComponent, " : "AUIWindow, ").AppendLine(contractName);
            sb.Append(indent).AppendLine("{");

            sb.Append(memberIndent).AppendLine("public override global::ObFramework.Core.IArchitecture GetArchitecture()");
            if (architecture.Length == 0)
            {
                sb.Append(bodyIndent)
                    .Append("=> throw new global::System.NotImplementedException(")
                    .Append(EditorNaming.ToCSharpStringLiteral($"No architecture was selected for {windowName}."))
                    .AppendLine(");");
            }
            else
            {
                sb.Append(bodyIndent).Append("=> global::").Append(architecture).AppendLine(".Interface;");
            }

            if (!component)
            {
                sb.AppendLine();
                sb.Append(memberIndent).AppendLine("public override global::ObFramework.Plugins.UI.EUILevel Level");
                sb.Append(bodyIndent).Append("=> global::ObFramework.Plugins.UI.EUILevel.").Append(level).AppendLine(";");
            }

            static string NativeType(GodotDesignerBindingEntry entry) =>
                entry.Kind == GodotDesignerBindingKind.Component
                    ? "global::ObFramework.Plugins.Godot.UI.AUIComponent"
                    : "global::Godot." + entry.ControlType;

            foreach (var entry in ordered)
            {
                sb.AppendLine();
                sb.Append(memberIndent).AppendLine("[global::Godot.ExportAttribute]");
                if (entry.Kind == GodotDesignerBindingKind.Command)
                {
                    GodotDesignerCdeRules.TryResolveCommandNames(entry.MemberName.Trim(), out _, out var commandName);
                    sb.Append(memberIndent)
                        .Append("[global::ObFramework.Plugins.UI.Controls.UIBindCommandAttribute(nameof(")
                        .Append(viewName).Append('.').Append(commandName).AppendLine("))]");
                }
                else if (entry.Kind == GodotDesignerBindingKind.Data)
                {
                    sb.Append(memberIndent)
                        .Append("[global::ObFramework.Plugins.UI.Controls.UIBindDataAttribute(nameof(")
                        .Append(viewName).Append('.').Append(entry.MemberName.Trim()).Append(')');
                    if (entry.Mode == GodotDesignerBindMode.TwoWay)
                        sb.Append(", Mode = global::ObFramework.Plugins.UI.Controls.UIBindMode.TwoWay");
                    if (!string.IsNullOrEmpty(entry.Format))
                        sb.Append(", Format = ").Append(EditorNaming.ToCSharpStringLiteral(entry.Format));
                    sb.AppendLine(")]");
                }
                sb.Append(memberIndent)
                    .Append("private ").Append(NativeType(entry))
                    .Append(' ').Append(entry.FieldName.Trim()).AppendLine(" = null!;");
            }

            if (emitReadyOverride)
            {
                sb.AppendLine();
                sb.Append(memberIndent).AppendLine("public override void _Ready()");
                sb.Append(memberIndent).AppendLine("{");
                sb.Append(bodyIndent).AppendLine("base._Ready();");
                sb.Append(bodyIndent).AppendLine("ResolveBoundControls();");
                sb.Append(bodyIndent).AppendLine("OnWindowReady();");
                sb.Append(memberIndent).AppendLine("}");
            }

            sb.AppendLine();
            sb.Append(memberIndent).AppendLine("private void ResolveBoundControls()");
            sb.Append(memberIndent).AppendLine("{");
            foreach (var entry in ordered)
            {
                sb.Append(bodyIndent)
                    .Append(entry.FieldName.Trim())
                    .Append(" ??= GetNodeOrNull<").Append(NativeType(entry)).Append(">(")
                    .Append(EditorNaming.ToCSharpStringLiteral(entry.NodePath.Trim()))
                    .AppendLine(");");
            }
            sb.Append(memberIndent).AppendLine("}");
            sb.AppendLine();
            sb.Append(memberIndent).AppendLine("partial void OnWindowReady();");

            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string? NormalizeLf(string? text) =>
            text == null ? null : text.Replace("\r\n", "\n").Replace('\r', '\n');

    }
}
#endif
