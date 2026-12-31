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
        public Dictionary<string, ViewDeclarations> ConverterTypes { get; set; } = new(StringComparer.Ordinal);
        public Func<string, ViewDeclarations?>? ResolveProjectType { get; set; }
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
        public Dictionary<string, List<ViewDeclarations.MethodSignature>> ViewMethods { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<ViewDeclarations.MethodSignature>> WindowMethods { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<string>> NotifyPropertySources { get; } = new(StringComparer.Ordinal);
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
            plan.ResolveProjectType = existing.ResolveProjectType;
            foreach (var pair in existing.ConverterTypes)
                plan.ConverterTypes[pair.Key] = pair.Value;

            var previous = NormalizeLf(existing.ViewGeneratedSource);
            if (previous != null && previous != BuildViewGeneratedSource(ns, viewName, contractName,
                    plan.Previous.HasContract, plan.PreviousProperties, plan.PreviousPropertyDeps, plan.PreviousCommands))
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
                    BuildViewManualTemplate(ns, viewName, plan.Commands.Values.Where(c => !plan.View.Hooks.Contains("On" + c.MethodName)),
                        plan.NewAsyncCommands, plan.NewViewCanExecuteStubs),
                    isProtectedManual: true, isModified: true));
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
                ns, viewName, contractName, !plan.View.NonPartialContract,
                plan.Properties, plan.PropertyCommandDeps, plan.Commands);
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
                    BuildWindowManualTemplate(ns, windowName, config.IsComponent, plan.NewWindowConverterStubs.Values, plan.NeedsOnBindingParseError),
                    isProtectedManual: true, isModified: true));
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
                config.Bindings, plan.ResolvedConverterTypes, config.IsComponent, emitReadyOverride: !manualWindowOverridesReady);
            var windowGenModified = !string.Equals(NormalizeLf(existing.WindowGeneratedSource), windowGenContent, StringComparison.Ordinal);
            files.Add(new GodotGeneratedFile(windowGenPath, GodotGeneratedFileRole.WindowGenerated,
                windowGenContent, isProtectedManual: false, isModified: windowGenModified));

            var result = new GodotDesignerGenerationResult(true, files, diagnostics);
            foreach (var pair in plan.Previous.Members.Concat(plan.View.Members))
                if (pair.Value.Readable) result.Members[pair.Key] = pair.Value;
            foreach (var pair in plan.View.Methods)
                result.ViewMethods[pair.Key] = pair.Value;
            foreach (var pair in plan.Window.Methods)
                result.WindowMethods[pair.Key] = pair.Value;
            foreach (var pair in plan.View.NotifyPropertySources)
                result.NotifyPropertySources[pair.Key] = pair.Value;
            return result;
        }

        private static string BuildViewManualTemplate(
            string ns,
            string viewName,
            IEnumerable<GodotDesignerCommandPlan> syncCommands,
            IEnumerable<GodotDesignerCommandPlan> asyncCommands,
            SortedDictionary<string, string?> canExecuteStubs)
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
            foreach (var cmd in syncCommands)
            {
                var param = cmd.ParameterType != null
                    ? GodotDesignerControlCatalog.QualifyType(cmd.ParameterType) + " value"
                    : string.Empty;
                sb.Append(indent).Append("    partial void On").Append(cmd.MethodName)
                    .Append('(').Append(param).AppendLine(") { }");
            }
            foreach (var cmd in asyncCommands)
            {
                sb.Append(indent).Append("    ").AppendLine(BuildRelayCommandAttribute(cmd));
                var args = new List<string>();
                if (cmd.ParameterType != null)
                    args.Add(GodotDesignerControlCatalog.QualifyType(cmd.ParameterType) + " value");
                args.Add("global::System.Threading.CancellationToken ct");
                sb.Append(indent).Append("    private async global::System.Threading.Tasks.Task ")
                    .Append(cmd.MethodName).Append('(').Append(string.Join(", ", args)).AppendLine(")");
                sb.Append(indent).AppendLine("    {");
                sb.Append(indent).AppendLine("        await global::System.Threading.Tasks.Task.CompletedTask;");
                sb.Append(indent).AppendLine("    }");
            }
            foreach (var pair in canExecuteStubs)
            {
                var param = pair.Value != null
                    ? GodotDesignerControlCatalog.QualifyType(pair.Value) + " value"
                    : string.Empty;
                sb.Append(indent).Append("    private bool ").Append(pair.Key)
                    .Append('(').Append(param).AppendLine(") => true;");
            }
            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildWindowManualTemplate(
            string ns,
            string windowName,
            bool component,
            IEnumerable<GodotDesignerConverterStub> converterStubs,
            bool emitParseErrorHook)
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
            sb.Append(indent).Append("public partial class ").Append(windowName)
                .AppendLine(component ? " : AUIComponent" : " : AUIWindow");
            sb.Append(indent).AppendLine("{");
            foreach (var stub in converterStubs)
            {
                var paramType = GodotDesignerControlCatalog.QualifyType(stub.ParameterType);
                var targetType = GodotDesignerControlCatalog.QualifyType(stub.ReturnOrOutType);
                if (stub.IsTryConvertBack)
                {
                    sb.Append(indent).Append("    private bool ").Append(stub.Name)
                        .Append('(').Append(paramType).Append(" value, out ").Append(targetType)
                        .AppendLine(" result) { result = default!; return false; }");
                }
                else
                {
                    var body = targetType == "string" ? "global::System.Convert.ToString(value) ?? string.Empty" : "default!";
                    sb.Append(indent).Append("    private ").Append(targetType).Append(' ').Append(stub.Name)
                        .Append('(').Append(paramType).Append(" value) => ").Append(body).AppendLine(";");
                }
            }
            if (emitParseErrorHook)
            {
                sb.Append(indent).AppendLine("    partial void OnBindingParseError(string fieldName, string propertyName, object rawValue) { }");
            }
            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildRelayCommandAttribute(GodotDesignerCommandPlan cmd)
        {
            var args = new List<string>();
            if (!string.IsNullOrEmpty(cmd.CanExecute))
                args.Add("CanExecute = nameof(" + cmd.CanExecute + ")");
            if (cmd.IsAsync && cmd.AllowConcurrentExecutions)
                args.Add("AllowConcurrentExecutions = true");
            if (cmd.IsAsync && !cmd.CancelOnClose)
                args.Add("CancelOnClose = false");
            return args.Count == 0
                ? "[global::ObFramework.Plugins.UI.RelayCommandAttribute]"
                : "[global::ObFramework.Plugins.UI.RelayCommandAttribute(" + string.Join(", ", args) + ")]";
        }

        private static string BuildViewGeneratedSource(
            string ns,
            string viewName,
            string contractName,
            bool emitContract,
            SortedDictionary<string, string> dataProperties,
            SortedDictionary<string, SortedSet<string>> propertyCommandDeps,
            SortedDictionary<string, GodotDesignerCommandPlan> commands)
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
                var dataType = GodotDesignerControlCatalog.QualifyType(pair.Value);
                GodotDesignerCdeRules.TryBuildBackingFieldName(propertyName, out var fieldName, out _);

                if (emittedAny)
                    sb.AppendLine();
                sb.Append(memberIndent).AppendLine("[global::ObFramework.Plugins.UI.ObservablePropertyAttribute]");
                if (propertyCommandDeps.TryGetValue(propertyName, out var deps))
                {
                    foreach (var cmdName in deps)
                        sb.Append(memberIndent).Append("[global::ObFramework.Plugins.UI.NotifyCanExecuteChangedForAttribute(nameof(")
                            .Append(cmdName).AppendLine("))]");
                }
                sb.Append(memberIndent).Append("private ").Append(dataType).Append(' ').Append(fieldName);
                var initializer = GodotDesignerControlCatalog.DefaultInitializer(pair.Value);
                if (initializer.Length > 0)
                    sb.Append(" = ").Append(initializer);
                sb.AppendLine(";");
                emittedAny = true;
            }

            foreach (var cmd in commands.Values)
            {
                var hookName = "On" + cmd.MethodName;
                var param = cmd.ParameterType != null
                    ? GodotDesignerControlCatalog.QualifyType(cmd.ParameterType) + " value"
                    : string.Empty;
                var arg = cmd.ParameterType != null ? "value" : string.Empty;
                if (emittedAny)
                    sb.AppendLine();
                sb.Append(memberIndent).AppendLine(BuildRelayCommandAttribute(cmd));
                sb.Append(memberIndent).Append("private void ").Append(cmd.MethodName)
                    .Append('(').Append(param).Append(") => ").Append(hookName)
                    .Append('(').Append(arg).AppendLine(");");
                sb.Append(memberIndent).Append("partial void ").Append(hookName)
                    .Append('(').Append(param).AppendLine(");");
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
            IReadOnlyDictionary<int, string> resolvedConverterTypes,
            bool component, bool emitReadyOverride)
        {
            var groups = bindings
                .Select((entry, index) => (Entry: entry, Index: index))
                .GroupBy(item => item.Entry.NodePath.Trim(), StringComparer.Ordinal)
                .Select(g => new
                {
                    NodePath = g.Key,
                    FieldName = g.First().Entry.FieldName.Trim(),
                    ControlType = g.First().Entry.ControlType,
                    Entries = g.OrderBy(e => e.Entry.Kind == GodotDesignerBindingKind.Command ? 0 : e.Entry.HasExplicitTarget ? 2 : 1)
                        .ThenBy(e => e.Entry.Target?.Trim() ?? string.Empty, StringComparer.Ordinal)
                        .ToArray(),
                })
                .OrderBy(g => g.FieldName, StringComparer.Ordinal)
                .ThenBy(g => g.NodePath, StringComparer.Ordinal)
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

            foreach (var group in groups)
            {
                var first = group.Entries[0].Entry;
                sb.AppendLine();
                sb.Append(memberIndent).AppendLine("[global::Godot.ExportAttribute]");
                foreach (var item in group.Entries)
                {
                    var entry = item.Entry;
                    if (entry.Kind == GodotDesignerBindingKind.Command)
                    {
                        GodotDesignerCdeRules.TryResolveCommandNames(entry.MemberName.Trim(), out _, out var commandName);
                        sb.Append(memberIndent)
                            .Append("[global::ObFramework.Plugins.UI.Controls.UIBindCommandAttribute(nameof(")
                            .Append(viewName).Append('.').Append(commandName).AppendLine("))]");
                    }
                    else if (entry.Kind == GodotDesignerBindingKind.Data)
                    {
                        resolvedConverterTypes.TryGetValue(item.Index, out var resolvedConverterType);
                        sb.Append(memberIndent).AppendLine(BuildDataAttribute(viewName, entry, resolvedConverterType));
                    }
                }
                sb.Append(memberIndent)
                    .Append("private ").Append(NativeType(first))
                    .Append(' ').Append(group.FieldName).AppendLine(" = null!;");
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
            foreach (var group in groups)
            {
                sb.Append(bodyIndent)
                    .Append(group.FieldName)
                    .Append(" ??= GetNodeOrNull<").Append(NativeType(group.Entries[0].Entry)).Append(">(")
                    .Append(EditorNaming.ToCSharpStringLiteral(group.NodePath))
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

        private static string BuildDataAttribute(string viewName, GodotDesignerBindingEntry entry, string? resolvedConverterType)
        {
            var memberName = entry.MemberName.Trim();
            var memberArg = memberName.IndexOf('.') >= 0
                ? EditorNaming.ToCSharpStringLiteral(memberName)
                : "nameof(" + viewName + "." + memberName + ")";
            var sb = new StringBuilder();
            sb.Append("[global::ObFramework.Plugins.UI.Controls.UIBindDataAttribute(")
                .Append(memberArg);
            if (entry.HasExplicitTarget)
                sb.Append(", Target = ").Append(EditorNaming.ToCSharpStringLiteral(entry.Target!.Trim()));
            if (entry.Mode == GodotDesignerBindMode.TwoWay)
                sb.Append(", Mode = global::ObFramework.Plugins.UI.Controls.UIBindMode.TwoWay");
            if (!string.IsNullOrEmpty(entry.Format))
                sb.Append(", Format = ").Append(EditorNaming.ToCSharpStringLiteral(entry.Format));
            if (entry.Invert)
                sb.Append(", Invert = true");
            if (entry.TrueValue != null && entry.TrueValue.TryFormatLiteral(out var trueLit, out _))
                sb.Append(", TrueValue = ").Append(trueLit);
            if (entry.FalseValue != null && entry.FalseValue.TryFormatLiteral(out var falseLit, out _))
                sb.Append(", FalseValue = ").Append(falseLit);
            if (entry.HasEnumMap)
            {
                sb.Append(", Map = new object[] { ");
                var first = true;
                foreach (var pair in entry.Map!)
                {
                    if (!first) sb.Append(", ");
                    first = false;
                    var keyLit = "null";
                    if (pair.Key != null)
                        pair.Key.TryFormatLiteral(out keyLit, out _);
                    pair.Value.TryFormatLiteral(out var valLit, out _);
                    sb.Append(keyLit).Append(", ").Append(valLit);
                }
                sb.Append(" }");
            }
            if (entry.DefaultValue != null && entry.DefaultValue.TryFormatLiteral(out var defaultLit, out _))
                sb.Append(", DefaultValue = ").Append(defaultLit);
            if (entry.HasConverter)
                sb.Append(", Converter = ").Append(EditorNaming.ToCSharpStringLiteral(entry.Converter!.Trim()));
            if (entry.HasConvertBack)
                sb.Append(", ConvertBack = ").Append(EditorNaming.ToCSharpStringLiteral(entry.ConvertBack!.Trim()));
            if (entry.HasConverterType)
            {
                var convType = (resolvedConverterType ?? entry.ConverterType!).Trim().Replace("global::", string.Empty);
                sb.Append(", ConverterType = typeof(global::").Append(convType).Append(')');
            }
            sb.Append(")]");
            return sb.ToString();
        }

        private static string? NormalizeLf(string? text) =>
            text == null ? null : text.Replace("\r\n", "\n").Replace('\r', '\n');
    }
}
#endif
