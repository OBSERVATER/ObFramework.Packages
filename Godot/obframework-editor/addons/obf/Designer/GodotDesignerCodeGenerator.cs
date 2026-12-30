#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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

            existing ??= new GodotDesignerExistingSources();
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
                    BuildViewManualTemplate(ns, viewName), isProtectedManual: true, isModified: true));
            }

            // 2. Generated View declarations (zero Godot references, C# 9 compatible).
            var manualViewMembers = CollectDeclaredIdentifiers(existing.ViewManualSource);
            var hasNonPartialContract = HasNonPartialInterface(existing.ViewManualSource, contractName) ||
                                        HasNonPartialInterface(existing.ContractManualSource, contractName);
            if (hasNonPartialContract)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(
                    GodotDesignerSeverity.Info,
                    "OBFD201",
                    $"检测到已有非 partial 接口 '{contractName}'，跳过 View.g.cs 中的接口声明。",
                    contractName));
            }

            var viewGenContent = BuildViewGeneratedSource(
                ns, viewName, contractName, !hasNonPartialContract, config.Bindings, existing.ViewGeneratedSource, manualViewMembers, diagnostics);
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
                    BuildWindowManualTemplate(ns, windowName), isProtectedManual: true, isModified: true));
            }

            // 4. Generated Window native references and binding attributes (C# 9 compatible).
            var manualWindowOverridesReady = OverridesReady(existing.WindowManualSource);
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
                config.Bindings, emitReadyOverride: !manualWindowOverridesReady);
            var windowGenModified = !string.Equals(NormalizeLf(existing.WindowGeneratedSource), windowGenContent, StringComparison.Ordinal);
            files.Add(new GodotGeneratedFile(windowGenPath, GodotGeneratedFileRole.WindowGenerated,
                windowGenContent, isProtectedManual: false, isModified: windowGenModified));

            return new GodotDesignerGenerationResult(true, files, diagnostics);
        }

        private static string BuildViewManualTemplate(string ns, string viewName)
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
            sb.Append(indent).AppendLine("}");
            if (ns.Length > 0)
                sb.AppendLine("}");
            return NormalizeLf(sb.ToString())!;
        }

        private static string BuildWindowManualTemplate(string ns, string windowName)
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
            sb.Append(indent).Append("public partial class ").Append(windowName).AppendLine(" : AUIWindow");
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
            IReadOnlyList<GodotDesignerBindingEntry> bindings,
            string? previousSource,
            HashSet<string> manualMembers,
            List<GodotDesignerDiagnostic> diagnostics)
        {
            // Deduplicate data properties deterministically by ordinal property name.
            var dataProperties = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var commands = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in bindings)
            {
                var memberName = entry.MemberName.Trim();
                if (entry.Kind == GodotDesignerBindingKind.Data)
                {
                    if (!dataProperties.ContainsKey(memberName))
                        dataProperties.Add(memberName, entry.DataType);
                }
                else if (GodotDesignerCdeRules.TryResolveCommandNames(memberName, out var methodName, out _))
                {
                    if (!commands.ContainsKey(methodName))
                        commands.Add(methodName, memberName);
                }
            }

            // A local binding does not own a shared View member. Only recognize our own emitted declarations.
            if (previousSource != null && previousSource.Contains("// Generated by OBF UI Designer."))
            {
                foreach (Match match in Regex.Matches(previousSource,
                    @"\[global::ObFramework\.Plugins\.UI\.(ObservableProperty|RelayCommand)Attribute\]\s+private (\w+) (\w+)"))
                {
                    var name = match.Groups[3].Value;
                    if (manualMembers.Contains(name))
                        continue;
                    if (match.Groups[1].Value == "ObservableProperty")
                    {
                        var property = GodotDesignerCdeRules.GetPropertyName(name);
                        if (property == null || dataProperties.ContainsKey(property) || manualMembers.Contains(property))
                            continue;
                        dataProperties.Add(property, match.Groups[2].Value);
                        name = property;
                    }
                    else
                    {
                        if (commands.ContainsKey(name) || manualMembers.Contains(name + "Command"))
                            continue;
                        commands.Add(name, name + "Command");
                    }
                    diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Info, "OBFD205",
                        $"已保留当前窗口未绑定的 View 成员 '{name}'，其他窗口可能仍在使用。", name));
                }
            }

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

                if (manualMembers.Contains(propertyName) || manualMembers.Contains(fieldName))
                {
                    diagnostics.Add(new GodotDesignerDiagnostic(
                        GodotDesignerSeverity.Info,
                        "OBFD203",
                        $"复用 {viewName}.cs 中已有的成员 '{propertyName}'。",
                        propertyName));
                    continue;
                }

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

            foreach (var pair in commands)
            {
                var methodName = pair.Key;
                var hookName = "On" + methodName;
                if (manualMembers.Contains(methodName) || manualMembers.Contains(methodName + "Command"))
                {
                    diagnostics.Add(new GodotDesignerDiagnostic(
                        GodotDesignerSeverity.Info,
                        "OBFD204",
                        $"复用 {viewName}.cs 中已有的命令成员 '{methodName}'。",
                        methodName));
                    continue;
                }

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
            bool emitReadyOverride)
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
                .Append(" : global::ObFramework.Plugins.Godot.UI.AUIWindow, ").AppendLine(contractName);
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

            sb.AppendLine();
            sb.Append(memberIndent).AppendLine("public override global::ObFramework.Plugins.UI.EUILevel Level");
            sb.Append(bodyIndent).Append("=> global::ObFramework.Plugins.UI.EUILevel.").Append(level).AppendLine(";");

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
                else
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
                    .Append("private global::Godot.").Append(entry.ControlType)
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
                    .Append(" ??= GetNodeOrNull<global::Godot.").Append(entry.ControlType).Append(">(")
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

        private static string StripCommentsAndStrings(string source)
        {
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    sb.Append('\n');
                }
                else if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i++;
                    sb.Append(' ');
                }
                else if (c == '@' && next == '"')
                {
                    i += 2;
                    while (i < source.Length)
                    {
                        if (source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"') { i += 2; continue; }
                        if (source[i] == '"') break;
                        i++;
                    }
                    sb.Append(' ');
                }
                else if (c == '"')
                {
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == '"') break;
                        i++;
                    }
                    sb.Append(' ');
                }
                else if (c == '\'')
                {
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == '\'') break;
                        i++;
                    }
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static HashSet<string> CollectDeclaredIdentifiers(string? source)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(source))
                return result;
            var cleaned = StripCommentsAndStrings(source!);
            // Lightweight declaration scan without Roslyn inside Godot editor:
            // matches field, property, method, and nested type names inside a hand-written View partial.
            foreach (Match match in Regex.Matches(cleaned,
                @"\b(?:private|protected|internal|public)\s+(?:static\s+|readonly\s+|virtual\s+|override\s+|sealed\s+|async\s+|new\s+|partial\s+)*(?:[\w.<>\[\],\s?]+?)\s+(?<name>@?[A-Za-z_][A-Za-z0-9_]*)\s*(?:=|;|\{|\(|=>)",
                RegexOptions.CultureInvariant))
            {
                result.Add(match.Groups["name"].Value.TrimStart('@'));
            }
            return result;
        }

        private static bool OverridesReady(string? source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return false;
            var cleaned = StripCommentsAndStrings(source!);
            return Regex.IsMatch(cleaned, @"\boverride\s+void\s+_Ready\s*\(", RegexOptions.CultureInvariant);
        }

        private static bool HasNonPartialInterface(string? source, string contractName)
        {
            if (string.IsNullOrWhiteSpace(source))
                return false;
            var cleaned = StripCommentsAndStrings(source!);
            var pattern = @"(?<!\bpartial\s+)\binterface\s+" + Regex.Escape(contractName) + @"\b";
            return Regex.IsMatch(cleaned, pattern, RegexOptions.CultureInvariant);
        }
    }
}
#endif
