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
                var inputs = new Dictionary<string, string?>();
                string? Read(string name)
                {
                    var path = Path.Combine(root, dir, name + ".cs");
                    return inputs[path] = File.Exists(path) ? File.ReadAllText(path) : null;
                }
                var existing = new GodotDesignerExistingSources
                {
                    ViewManualSource = Read(view),
                    ViewGeneratedSource = Read(view + ".g"),
                    WindowManualSource = Read(window),
                    WindowGeneratedSource = Read(window + ".g"),
                    ContractManualSource = Read(contract),
                    AdditionalSources = ViewDeclarations.OtherSources(root, inputs.Keys, view, window, contract)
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
