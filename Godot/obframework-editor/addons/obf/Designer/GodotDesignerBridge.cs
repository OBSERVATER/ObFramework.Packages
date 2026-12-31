#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal sealed class GodotUiTarget
    {
        public GodotUiTarget(
            string scenePath,
            string windowPath,
            string windowName,
            string? rawMetadata,
            IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo> allSupportedNodes,
            Func<GodotDesignerConfig, IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo>> collectSnapshot,
            object? nativeHandle = null)
        {
            ScenePath = scenePath ?? string.Empty;
            WindowPath = string.IsNullOrEmpty(windowPath) ? "." : windowPath;
            WindowName = windowName ?? string.Empty;
            RawMetadata = rawMetadata;
            AllSupportedNodes = allSupportedNodes;
            CollectSnapshot = collectSnapshot;
            NativeHandle = nativeHandle;
        }

        public string ScenePath { get; }
        public string WindowPath { get; }
        public string WindowName { get; }
        public string? RawMetadata { get; }
        public IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo> AllSupportedNodes { get; }
        public Func<GodotDesignerConfig, IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo>> CollectSnapshot { get; }
        public object? NativeHandle { get; }
    }

    internal interface IGodotUiScenePort
    {
        string ProjectRoot { get; }
        bool TryResolveTarget(string? scenePath, string? windowPath, bool allowOpen,
            out GodotUiTarget? target, out string errorCode, out string message);
        bool TrySaveMetadata(GodotUiTarget target, string json, bool saveScene,
            out string errorCode, out string message);
        void NotifyGenerated(GodotUiTarget target, bool anyModified);
    }

    internal sealed class GodotUiBridgeOutcome
    {
        public GodotUiBridgeOutcome(bool ok, string errorCode, string payloadJson)
        {
            Ok = ok;
            ErrorCode = errorCode;
            PayloadJson = payloadJson;
        }

        public bool Ok { get; }
        public string ErrorCode { get; }
        public string PayloadJson { get; }
    }

    internal sealed class GodotUiTargetRequest
    {
        public string? ScenePath { get; set; }
        public string? WindowPath { get; set; }
        public bool OpenScene { get; set; }
    }

    internal sealed class GodotUiBindContextPatch
    {
        public bool? IsComponent { get; set; }
        public string? Namespace { get; set; }
        public string? ViewName { get; set; }
        public string? WindowName { get; set; }
        public string? ContractName { get; set; }
        public string? ArchitectureType { get; set; }
        public string? Level { get; set; }
        public string? ScriptDirectory { get; set; }
    }

    internal sealed class GodotUiBindOperation
    {
        // "add" | "set" | "remove" | "batch"
        public string Op { get; set; } = string.Empty;
        public string? NodePath { get; set; }
        public string? ControlType { get; set; }
        public string? FieldName { get; set; }
        public GodotDesignerBindingKind? Kind { get; set; }
        public string? MemberName { get; set; }
        public string? DataType { get; set; }
        public GodotDesignerBindMode? Mode { get; set; }
        public string? Format { get; set; }
        public List<string>? NodePaths { get; set; }
    }

    internal sealed class GodotUiBindRequest
    {
        public string? ScenePath { get; set; }
        public string? WindowPath { get; set; }
        public bool OpenScene { get; set; }
        public string? ExpectedConfigHash { get; set; }
        public bool SaveScene { get; set; } = true;
        public bool DryRun { get; set; }
        public GodotUiBindContextPatch? Context { get; set; }
        public List<GodotUiBindOperation>? Operations { get; set; }
    }

    internal sealed class GodotUiGenerateRequest
    {
        public string? ScenePath { get; set; }
        public string? WindowPath { get; set; }
        public bool OpenScene { get; set; }
        public string? ExpectedConfigHash { get; set; }
        public bool DryRun { get; set; }
    }

    internal static class GodotDesignerBridge
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() },
        };

        public static GodotDesignerConfig SeedDefaults(string windowNodeName, string sceneFilePath)
        {
            var config = new GodotDesignerConfig();
            var stem = EditorNaming.ToPascalCase(windowNodeName ?? string.Empty);
            if (string.IsNullOrEmpty(stem))
                stem = "New";
            if (stem.EndsWith("Window", StringComparison.Ordinal) && stem.Length > "Window".Length)
                stem = stem.Substring(0, stem.Length - "Window".Length);
            config.ViewName = stem + "View";
            config.WindowName = stem + "Window";
            config.ContractName = EditorNaming.DefaultContractName(config.ViewName);
            if (!string.IsNullOrEmpty(sceneFilePath) && sceneFilePath.StartsWith("res://", StringComparison.Ordinal))
            {
                var dir = Path.GetDirectoryName(sceneFilePath.Substring(6))?.Replace('\\', '/') ?? string.Empty;
                config.ScriptDirectory = string.IsNullOrEmpty(dir) ? "UI" : dir;
            }
            return config;
        }

        public static string ComputeConfigHash(GodotDesignerConfig config) =>
            ComputeTextHash(GodotDesignerMetadataCodec.Serialize(config));

        public static string ComputeRawConfigHash(string? rawMetadata)
        {
            if (string.IsNullOrWhiteSpace(rawMetadata))
                return string.Empty;
            return GodotDesignerMetadataCodec.TryDeserialize(rawMetadata, out var parsed, out _)
                ? ComputeConfigHash(parsed)
                : ComputeTextHash(rawMetadata!);
        }

        private static string ComputeTextHash(string text)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var chars = new char[bytes.Length * 2];
            const string hex = "0123456789abcdef";
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = hex[bytes[i] >> 4];
                chars[i * 2 + 1] = hex[bytes[i] & 0xF];
            }
            return new string(chars);
        }

        public static GodotUiBridgeOutcome Handle(string action, string payloadJson, IGodotUiScenePort port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            try
            {
                return action switch
                {
                    "inspect" => HandleInspect(Deserialize<GodotUiTargetRequest>(payloadJson), port),
                    "validate" => HandleValidate(Deserialize<GodotUiTargetRequest>(payloadJson), port),
                    "bind" => HandleBind(Deserialize<GodotUiBindRequest>(payloadJson), port),
                    "generate" => HandleGenerate(Deserialize<GodotUiGenerateRequest>(payloadJson), port),
                    _ => Fail("invalid_request", $"Unsupported UI bridge action '{action}'."),
                };
            }
            catch (JsonException ex)
            {
                return Fail("invalid_request", $"Invalid request JSON: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return Fail("io_error", ex.Message);
            }
        }

        private static T Deserialize<T>(string json) where T : class, new() =>
            string.IsNullOrWhiteSpace(json)
                ? new T()
                : (JsonSerializer.Deserialize<T>(json, JsonOptions) ?? new T());

        private static GodotUiBridgeOutcome HandleInspect(GodotUiTargetRequest request, IGodotUiScenePort port)
        {
            if (!port.TryResolveTarget(request.ScenePath, request.WindowPath, request.OpenScene, out var target, out var err, out var msg))
                return Fail(err, msg);

            var hasMetadata = !string.IsNullOrWhiteSpace(target!.RawMetadata);
            GodotDesignerConfig config;
            var diagnostics = new List<GodotDesignerDiagnostic>();
            if (hasMetadata)
            {
                if (!GodotDesignerMetadataCodec.TryDeserialize(target.RawMetadata, out config, out var parseError))
                {
                    return Fail("invalid_metadata", parseError ?? "无法解析窗口元数据。", new
                    {
                        scenePath = target.ScenePath,
                        windowPath = target.WindowPath,
                        hasMetadata = true,
                        configHash = ComputeRawConfigHash(target.RawMetadata),
                    });
                }
            }
            else
            {
                config = SeedDefaults(target.WindowName, target.ScenePath);
            }

            var probe = GodotDesignerMetadataCodec.Clone(config);
            var snapshot = target.CollectSnapshot(probe);
            var result = GodotDesignerWorkspace.Run(port.ProjectRoot, probe, target.ScenePath, snapshot, write: false);
            diagnostics.AddRange(result.Diagnostics);

            var boundPaths = new HashSet<string>(config.Bindings.Select(b => b.NodePath), StringComparer.Ordinal);
            var nodes = target.AllSupportedNodes.Values
                .OrderBy(n => n.NodePath, StringComparer.Ordinal)
                .Select(n => new
                {
                    nodePath = n.NodePath,
                    controlType = n.ControlType,
                    bound = boundPaths.Contains(n.NodePath),
                })
                .ToList();

            var members = result.Members
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new
                {
                    name = p.Key,
                    type = p.Value.Type,
                    command = p.Value.Command,
                    writable = p.Value.Writable,
                    readable = p.Value.Readable,
                })
                .ToList();

            return Ok(new
            {
                scenePath = target.ScenePath,
                windowPath = target.WindowPath,
                hasMetadata,
                configHash = hasMetadata ? ComputeConfigHash(config) : string.Empty,
                config,
                nodes,
                members,
                diagnostics = FormatDiagnostics(diagnostics),
            });
        }

        private static GodotUiBridgeOutcome HandleValidate(GodotUiTargetRequest request, IGodotUiScenePort port)
        {
            if (!port.TryResolveTarget(request.ScenePath, request.WindowPath, request.OpenScene, out var target, out var err, out var msg))
                return Fail(err, msg);

            if (!TryLoadConfig(target!, out var config, out var hash, out var fail))
                return fail!;

            var snapshot = target!.CollectSnapshot(config);
            var result = GodotDesignerWorkspace.Run(port.ProjectRoot, config, target.ScenePath, snapshot, write: false);
            var errorCount = result.Diagnostics.Count(d => d.IsError);
            var warningCount = result.Diagnostics.Count(d => d.Severity == GodotDesignerSeverity.Warning);
            var payload = new
            {
                scenePath = target.ScenePath,
                windowPath = target.WindowPath,
                configHash = hash,
                errorCount,
                warningCount,
                diagnostics = FormatDiagnostics(result.Diagnostics),
                members = result.Members.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new { name = p.Key, type = p.Value.Type, command = p.Value.Command, writable = p.Value.Writable })
                    .ToList(),
                files = result.Files.Select(f => new
                {
                    relativePath = f.RelativePath,
                    role = f.Role.ToString(),
                    isModified = f.IsModified,
                }).ToList(),
            };
            return result.Success
                ? Ok(payload)
                : Fail("validation_failed", $"校验失败：{errorCount} 个错误，{warningCount} 个警告。", payload);
        }

        private static GodotUiBridgeOutcome HandleBind(GodotUiBindRequest request, IGodotUiScenePort port)
        {
            if (!port.TryResolveTarget(request.ScenePath, request.WindowPath, request.OpenScene, out var target, out var err, out var msg))
                return Fail(err, msg);

            var hasMetadata = !string.IsNullOrWhiteSpace(target!.RawMetadata);
            GodotDesignerConfig current;
            string currentHash;
            if (hasMetadata)
            {
                if (!GodotDesignerMetadataCodec.TryDeserialize(target.RawMetadata, out current, out var parseError))
                    return Fail("invalid_metadata", parseError ?? "无法解析窗口元数据。");
                currentHash = ComputeConfigHash(current);
            }
            else
            {
                current = SeedDefaults(target.WindowName, target.ScenePath);
                currentHash = string.Empty;
            }

            if (request.ExpectedConfigHash != null &&
                !string.Equals(currentHash, request.ExpectedConfigHash, StringComparison.OrdinalIgnoreCase))
            {
                return Fail("conflict", "窗口绑定配置已发生变化，请重新执行 inspect 后重试。", new
                {
                    scenePath = target.ScenePath,
                    windowPath = target.WindowPath,
                    expectedConfigHash = request.ExpectedConfigHash,
                    currentConfigHash = currentHash,
                });
            }

            if (request.SaveScene && !request.DryRun && string.IsNullOrEmpty(target.ScenePath))
                return Fail("unsaved_scene", "请先保存当前场景，再写入并保存绑定配置。");

            var draft = GodotDesignerMetadataCodec.Clone(current);
            ApplyContextPatch(draft, request.Context);

            var opErrors = new List<GodotDesignerDiagnostic>();
            var operations = request.Operations ?? new List<GodotUiBindOperation>();
            if (operations.Count > 0)
            {
                // Discover existing View members once so batch matching shares exact #17 semantics.
                var probe = GodotDesignerMetadataCodec.Clone(draft);
                probe.Bindings.Clear();
                var members = GodotDesignerWorkspace.Run(port.ProjectRoot, probe, target.ScenePath,
                    new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal), write: false).Members;

                foreach (var op in operations)
                {
                    if (!ApplyOperation(draft, op, target.AllSupportedNodes, members, opErrors, out var opErrorCode))
                    {
                        return Fail(opErrorCode, opErrors.Last().Message, new
                        {
                            scenePath = target.ScenePath,
                            windowPath = target.WindowPath,
                            configHash = currentHash,
                            diagnostics = FormatDiagnostics(opErrors),
                        });
                    }
                }
            }

            var snapshot = target.CollectSnapshot(draft);
            var validation = GodotDesignerWorkspace.Run(port.ProjectRoot, draft, target.ScenePath, snapshot, write: false);
            var newHash = ComputeConfigHash(draft);
            if (!validation.Success)
            {
                return Fail("validation_failed",
                    $"绑定配置校验失败：{validation.Diagnostics.Count(d => d.IsError)} 个错误，原资产未修改。",
                    new
                    {
                        scenePath = target.ScenePath,
                        windowPath = target.WindowPath,
                        configHash = currentHash,
                        applied = false,
                        saved = false,
                        diagnostics = FormatDiagnostics(validation.Diagnostics),
                    });
            }

            if (request.DryRun)
            {
                return Ok(new
                {
                    scenePath = target.ScenePath,
                    windowPath = target.WindowPath,
                    configHash = newHash,
                    previousConfigHash = currentHash,
                    applied = false,
                    saved = false,
                    dryRun = true,
                    config = draft,
                    diagnostics = FormatDiagnostics(validation.Diagnostics),
                });
            }

            var serialized = GodotDesignerMetadataCodec.Serialize(draft);
            if (!port.TrySaveMetadata(target, serialized, request.SaveScene, out var saveErrorCode, out var saveError))
                return Fail(saveErrorCode, saveError);

            return Ok(new
            {
                scenePath = target.ScenePath,
                windowPath = target.WindowPath,
                configHash = newHash,
                previousConfigHash = currentHash,
                applied = true,
                saved = request.SaveScene,
                config = draft,
                diagnostics = FormatDiagnostics(validation.Diagnostics),
            });
        }

        private static GodotUiBridgeOutcome HandleGenerate(GodotUiGenerateRequest request, IGodotUiScenePort port)
        {
            if (!port.TryResolveTarget(request.ScenePath, request.WindowPath, request.OpenScene, out var target, out var err, out var msg))
                return Fail(err, msg);

            if (string.IsNullOrEmpty(target!.ScenePath))
                return Fail("unsaved_scene", "请先保存当前场景，再执行代码生成。");

            if (!TryLoadConfig(target, out var config, out var currentHash, out var fail))
                return fail!;

            if (request.ExpectedConfigHash != null &&
                !string.Equals(currentHash, request.ExpectedConfigHash, StringComparison.OrdinalIgnoreCase))
            {
                return Fail("conflict", "窗口绑定配置已发生变化，请重新执行 inspect 后再生成。", new
                {
                    scenePath = target.ScenePath,
                    windowPath = target.WindowPath,
                    expectedConfigHash = request.ExpectedConfigHash,
                    currentConfigHash = currentHash,
                });
            }

            var snapshot = target.CollectSnapshot(config);
            var result = GodotDesignerWorkspace.Run(port.ProjectRoot, config, target.ScenePath, snapshot, write: !request.DryRun);
            var files = result.Files.Select(f => new
            {
                relativePath = f.RelativePath,
                role = f.Role.ToString(),
                isModified = f.IsModified,
            }).ToList();

            if (!result.Success)
            {
                return Fail("validation_failed",
                    $"生成中止：发现 {result.Diagnostics.Count(d => d.IsError)} 个错误，未写入任何文件。",
                    new
                    {
                        scenePath = target.ScenePath,
                        windowPath = target.WindowPath,
                        configHash = currentHash,
                        writtenCount = 0,
                        keptCount = 0,
                        files,
                        diagnostics = FormatDiagnostics(result.Diagnostics),
                    });
            }

            var modifiedCount = result.Files.Count(f => f.IsModified);
            if (!request.DryRun)
                port.NotifyGenerated(target, modifiedCount > 0);

            return Ok(new
            {
                scenePath = target.ScenePath,
                windowPath = target.WindowPath,
                configHash = currentHash,
                dryRun = request.DryRun,
                writtenCount = request.DryRun ? 0 : modifiedCount,
                keptCount = request.DryRun ? result.Files.Count : result.Files.Count - modifiedCount,
                files,
                diagnostics = FormatDiagnostics(result.Diagnostics),
            });
        }

        private static bool TryLoadConfig(GodotUiTarget target, out GodotDesignerConfig config, out string hash,
            out GodotUiBridgeOutcome? failure)
        {
            config = new GodotDesignerConfig();
            hash = string.Empty;
            failure = null;
            if (string.IsNullOrWhiteSpace(target.RawMetadata))
            {
                failure = Fail("missing_metadata", "窗口尚未写入 metadata/obf_ui_designer，请先通过编辑器或 ob ui bind 配置。", new
                {
                    scenePath = target.ScenePath,
                    windowPath = target.WindowPath,
                });
                return false;
            }
            if (!GodotDesignerMetadataCodec.TryDeserialize(target.RawMetadata, out config, out var parseError))
            {
                failure = Fail("invalid_metadata", parseError ?? "无法解析窗口元数据。", new
                {
                    scenePath = target.ScenePath,
                    windowPath = target.WindowPath,
                    configHash = ComputeRawConfigHash(target.RawMetadata),
                });
                return false;
            }
            hash = ComputeConfigHash(config);
            return true;
        }

        private static void ApplyContextPatch(GodotDesignerConfig config, GodotUiBindContextPatch? patch)
        {
            if (patch == null) return;
            if (patch.IsComponent.HasValue) config.IsComponent = patch.IsComponent.Value;
            if (patch.Namespace != null) config.Namespace = patch.Namespace.Trim();
            if (patch.ViewName != null) config.ViewName = patch.ViewName.Trim();
            if (patch.WindowName != null) config.WindowName = patch.WindowName.Trim();
            if (patch.ContractName != null) config.ContractName = patch.ContractName.Trim();
            if (patch.ArchitectureType != null) config.ArchitectureType = patch.ArchitectureType.Trim();
            if (patch.Level != null) config.Level = patch.Level.Trim();
            if (patch.ScriptDirectory != null) config.ScriptDirectory = patch.ScriptDirectory.Trim();
        }

        private static bool ApplyOperation(
            GodotDesignerConfig draft,
            GodotUiBindOperation op,
            IReadOnlyDictionary<string, GodotDesignerSceneNodeInfo> allNodes,
            IReadOnlyDictionary<string, ViewDeclarations.Member> members,
            List<GodotDesignerDiagnostic> errors,
            out string errorCode)
        {
            errorCode = "validation_failed";
            var action = (op?.Op ?? string.Empty).Trim().ToLowerInvariant();
            switch (action)
            {
                case "add":
                {
                    var nodePath = (op!.NodePath ?? string.Empty).Trim();
                    if (nodePath.Length == 0 || nodePath.StartsWith("/", StringComparison.Ordinal))
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD102",
                            "节点路径不能为空，且必须是相对于 Window 根节点的路径。", nodePath));
                        return false;
                    }
                    if (draft.Bindings.Any(b => string.Equals(b.NodePath, nodePath, StringComparison.Ordinal)))
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD103",
                            $"节点 '{nodePath}' 已存在绑定，请使用 set 更新。", nodePath));
                        return false;
                    }
                    string controlType;
                    if (!string.IsNullOrWhiteSpace(op.ControlType))
                        controlType = op.ControlType!.Trim();
                    else if (allNodes.TryGetValue(nodePath, out var discovered))
                        controlType = discovered.ControlType;
                    else
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            $"场景中找不到受支持的节点 '{nodePath}'。", nodePath));
                        return false;
                    }
                    if (!GodotDesignerControlCatalog.IsSupportedControl(controlType))
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD104",
                            $"不支持的控件类型 '{controlType}'。", nodePath));
                        return false;
                    }
                    var nodeName = nodePath.Split('/').Last();
                    var entry = GodotDesignerControlCatalog.CreateDefaultEntry(nodePath, nodeName, controlType);
                    ApplyEntryOverrides(entry, op);
                    draft.Bindings.Add(entry);
                    return true;
                }
                case "set":
                {
                    var nodePath = (op!.NodePath ?? string.Empty).Trim();
                    var entry = draft.Bindings.FirstOrDefault(b => string.Equals(b.NodePath, nodePath, StringComparison.Ordinal));
                    if (entry == null)
                    {
                        errorCode = "missing_binding";
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            $"找不到节点 '{nodePath}' 的现有绑定。", nodePath));
                        return false;
                    }
                    if (!string.IsNullOrWhiteSpace(op.ControlType))
                        entry.ControlType = op.ControlType!.Trim();
                    ApplyEntryOverrides(entry, op);
                    return true;
                }
                case "remove":
                {
                    var nodePath = (op!.NodePath ?? string.Empty).Trim();
                    var index = draft.Bindings.FindIndex(b => string.Equals(b.NodePath, nodePath, StringComparison.Ordinal));
                    if (index < 0)
                    {
                        errorCode = "missing_binding";
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            $"找不到要移除的绑定 '{nodePath}'。", nodePath));
                        return false;
                    }
                    draft.Bindings.RemoveAt(index);
                    return true;
                }
                case "batch":
                {
                    List<GodotDesignerSceneNodeInfo> candidates;
                    if (op!.NodePaths != null && op.NodePaths.Count > 0)
                    {
                        candidates = new List<GodotDesignerSceneNodeInfo>(op.NodePaths.Count);
                        foreach (var raw in op.NodePaths)
                        {
                            var path = (raw ?? string.Empty).Trim();
                            if (!allNodes.TryGetValue(path, out var info))
                            {
                                errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                                    $"批量匹配找不到受支持的节点 '{path}'。", path));
                                return false;
                            }
                            candidates.Add(info);
                        }
                    }
                    else
                    {
                        candidates = allNodes.Values.OrderBy(n => n.NodePath, StringComparer.Ordinal).ToList();
                    }

                    var preview = GodotDesignerBatch.Preview(draft, candidates, members);
                    draft.Bindings = preview.Bindings;
                    return true;
                }
                default:
                    errorCode = "invalid_request";
                    errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD001",
                        $"不支持的绑定操作 '{op?.Op}'，仅支持 add、set、remove、batch。"));
                    return false;
            }
        }

        private static void ApplyEntryOverrides(GodotDesignerBindingEntry entry, GodotUiBindOperation op)
        {
            if (op.FieldName != null) entry.FieldName = op.FieldName.Trim();
            if (op.Kind.HasValue) entry.Kind = op.Kind.Value;
            if (op.MemberName != null) entry.MemberName = op.MemberName.Trim();
            if (op.DataType != null) entry.DataType = op.DataType.Trim();
            if (op.Mode.HasValue) entry.Mode = op.Mode.Value;
            if (op.Format != null) entry.Format = op.Format.Length == 0 ? null : op.Format;
        }

        private static object[] FormatDiagnostics(IReadOnlyList<GodotDesignerDiagnostic> diagnostics) =>
            diagnostics.Select(d => (object)new
            {
                severity = d.Severity.ToString(),
                code = d.Code,
                message = d.Message,
                target = d.Target,
            }).ToArray();

        private static GodotUiBridgeOutcome Ok(object payload) =>
            new(true, string.Empty, JsonSerializer.Serialize(payload, JsonOptions));

        private static GodotUiBridgeOutcome Fail(string errorCode, string message, object? extra = null)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["message"] = message,
            };
            if (extra != null)
            {
                var node = JsonSerializer.SerializeToElement(extra, JsonOptions);
                foreach (var prop in node.EnumerateObject())
                    dict[prop.Name] = prop.Value;
            }
            return new GodotUiBridgeOutcome(false, errorCode, JsonSerializer.Serialize(dict, JsonOptions));
        }
    }
}
#endif
