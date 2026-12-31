#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal static class GodotDesignerWorkspace
    {
        // Validation and generation use the same snapshot. Never scan while typing or redrawing.
        public static GodotDesignerGenerationResult Run(string root, GodotDesignerConfig config,
            string scenePath, IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo>? nodes, bool write)
        {
            var diagnostics = GodotDesignerValidator.Validate(config, nodes);
            if (GodotDesignerValidator.HasErrors(diagnostics))
                return new GodotDesignerGenerationResult(false, Array.Empty<GodotGeneratedFile>(), diagnostics);

            try
            {
                UISetupPaths.TryNormalizeModuleRelative(config.ScriptDirectory, "脚本输出目录", out var dir, out _);
                var view = config.ViewName.Trim();
                var window = config.WindowName.Trim();
                var contract = string.IsNullOrWhiteSpace(config.ContractName)
                    ? EditorNaming.DefaultContractName(view) : config.ContractName.Trim();
                var converterNames = config.Bindings
                    .Where(b => b.HasConverterType)
                    .Select(b => b.ConverterType!.Trim().Replace("global::", string.Empty))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                var shortNames = new HashSet<string>(StringComparer.Ordinal) { view, window, contract };
                foreach (var conv in converterNames)
                    shortNames.Add(conv.Split('.').Last());

                var inputs = new Dictionary<string, string?>();
                string? Read(string name)
                {
                    var path = Path.Combine(root, dir, name + ".cs");
                    return inputs[path] = File.Exists(path) ? File.ReadAllText(path) : null;
                }
                var viewManual = Read(view);
                var viewGenerated = Read(view + ".g");
                var windowManual = Read(window);
                var windowGenerated = Read(window + ".g");
                var contractManual = Read(contract);
                // A model reference in the View does not imply its declaration is in the same file.
                // Keep a single source snapshot for resolving all intermediate path types.
                var nested = config.Bindings.Any(b => b.MemberName.IndexOf('.') >= 0);
                var sources = ViewDeclarations.OtherSources(root, inputs.Keys,
                    nested ? Array.Empty<string>() : shortNames.ToArray()).ToList();
                var otherSources = nested
                    ? sources.Where(s => shortNames.Any(n => s.IndexOf(n, StringComparison.Ordinal) >= 0)).ToList()
                    : sources;
                var candidates = inputs.Values.OfType<string>().Concat(sources);
                var ns = config.Namespace.Trim();
                var converterTypes = new Dictionary<string, ViewDeclarations>(StringComparer.Ordinal);
                foreach (var fullName in converterNames)
                {
                    var parsed = FindProjectType(fullName, ns, candidates);
                    if (parsed != null)
                        converterTypes[fullName.IndexOf('.') < 0 && ns.Length > 0 ? ns + "." + fullName : fullName] = parsed;
                }
                var typeCache = new Dictionary<string, ViewDeclarations?>(
                    converterTypes.ToDictionary(p => p.Key, p => (ViewDeclarations?)p.Value, StringComparer.Ordinal),
                    StringComparer.Ordinal);

                var existing = new GodotDesignerExistingSources
                {
                    ViewManualSource = viewManual,
                    ViewGeneratedSource = viewGenerated,
                    WindowManualSource = windowManual,
                    WindowGeneratedSource = windowGenerated,
                    ContractManualSource = contractManual,
                    AdditionalSources = otherSources,
                    ConverterTypes = converterTypes,
                    ResolveProjectType = typeName =>
                    {
                        var key = typeName.Trim().Replace("global::", string.Empty);
                        if (typeCache.TryGetValue(key, out var cached))
                            return cached;
                        var resolved = FindProjectType(key, ns, candidates);
                        typeCache[key] = resolved;
                        return resolved;
                    },
                };
                var result = GodotDesignerCodeGenerator.GenerateValidated(config, scenePath, existing, diagnostics);
                if (write && result.Success)
                    Apply(root, result.Files, existing);
                return result;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD211",
                    $"无法安全读取或写入 UI 脚本：{ex.Message}"));
                return new GodotDesignerGenerationResult(false, Array.Empty<GodotGeneratedFile>(), diagnostics);
            }
        }

        private static ViewDeclarations? FindProjectType(string fullName, string defaultNs,
            IEnumerable<string> candidates)
        {
            var dot = fullName.LastIndexOf('.');
            var ns = dot >= 0 ? fullName.Substring(0, dot) : defaultNs;
            var typeName = dot >= 0 ? fullName.Substring(dot + 1) : fullName;
            var probe = new ViewDeclarations(ns, typeName, requirePartialClass: false);
            var found = false;
            foreach (var source in candidates)
            {
                if (source.IndexOf(typeName, StringComparison.Ordinal) < 0)
                    continue;
                if (probe.Add(source))
                    found = true;
            }
            if (found)
                return probe;

            // Support nested types such as Outer.Converters or ShopItem.Stats in namespace ns.
            var segments = fullName.Split('.');
            for (var split = segments.Length - 2; split >= 0; split--)
            {
                var candidateNs = string.Join(".", segments.Take(split));
                var nestedName = string.Join(".", segments.Skip(split));
                var nestedProbe = new ViewDeclarations(candidateNs, nestedName, requirePartialClass: false);
                foreach (var source in candidates)
                {
                    if (source.IndexOf(typeName, StringComparison.Ordinal) < 0)
                        continue;
                    if (nestedProbe.Add(source))
                        found = true;
                }
                if (found)
                    return nestedProbe;
            }
            return null;
        }

        private static void Apply(string root, IReadOnlyList<GodotGeneratedFile> files, GodotDesignerExistingSources existing)
        {
            var staged = new List<(string path, string temp, string? previous)>();
            var committed = new Stack<(string path, string? backup)>();
            try
            {
                foreach (var file in files.Where(f => f.IsModified))
                {
                    var path = Path.Combine(root, file.RelativePath);
                    var previous = file.Role == GodotGeneratedFileRole.ViewGenerated ? existing.ViewGeneratedSource :
                        file.Role == GodotGeneratedFileRole.WindowGenerated ? existing.WindowGeneratedSource : null;
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    staged.Add((path, temp, previous));
                    File.WriteAllText(temp, file.Content, new UTF8Encoding(false));
                }
                foreach (var (path, temp, previous) in staged)
                {
                    if (previous == null)
                    {
                        // A newly created manual script must never replace a file created since validation.
                        File.Move(temp, path);
                        committed.Push((path, null));
                    }
                    else
                    {
                        if (File.ReadAllText(path) != previous)
                            throw new IOException($"'{path}' 在生成期间已修改，请重新校验。");
                        File.Replace(temp, path, temp + ".bak");
                        committed.Push((path, temp + ".bak"));
                    }
                }
            }
            catch
            {
                while (committed.Count > 0)
                {
                    var (path, backup) = committed.Pop();
                    if (backup == null) File.Delete(path);
                    else File.Replace(backup, path, null);
                }
                throw;
            }
            finally
            {
                foreach (var item in staged) File.Delete(item.temp);
            }
            foreach (var item in committed)
                if (item.backup != null) File.Delete(item.backup);
        }
    }
}
#endif
