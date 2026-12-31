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
        public string? MatchTarget { get; set; }
        public string? ControlType { get; set; }
        public string? FieldName { get; set; }
        public GodotDesignerBindingKind? Kind { get; set; }
        public string? MemberName { get; set; }
        public string? DataType { get; set; }
        public GodotDesignerBindMode? Mode { get; set; }
        public string? Target { get; set; }
        public string? Format { get; set; }
        public bool? Invert { get; set; }
        public GodotDesignerConstant? TrueValue { get; set; }
        public GodotDesignerConstant? FalseValue { get; set; }
        public List<GodotDesignerMapEntry>? Map { get; set; }
        public GodotDesignerConstant? DefaultValue { get; set; }
        public bool ClearTransforms { get; set; }
        public string? Converter { get; set; }
        public string? ConvertBack { get; set; }
        public string? ConverterType { get; set; }
        public bool? IsAsync { get; set; }
        public string? CommandParameterType { get; set; }
        public bool? AllowConcurrentExecutions { get; set; }
        public bool? CancelOnClose { get; set; }
        public string? CanExecute { get; set; }
        public List<string>? CanExecuteDependsOn { get; set; }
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

            var members = FormatMembers(result);
            var canExecuteMethods = result.ViewMethods.Values
                .SelectMany(list => list)
                .Where(GodotDesignerControlCatalog.IsUsableCanExecuteMethod)
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .Select(m => new { name = m.Name, parameterTypes = m.ParameterTypes })
                .ToList();
            var localConverters = result.WindowMethods.Values
                .SelectMany(list => list)
                .Where(m => GodotDesignerControlCatalog.IsUsableConverterMethod(m, requireStatic: false))
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .Select(m => new { name = m.Name, returnType = m.ReturnType, parameterTypes = m.ParameterTypes, isOut = m.IsOut, isStatic = m.IsStatic })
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
                canExecuteMethods,
                localConverters,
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
                members = FormatMembers(result),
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
                            "节点路径不能为空，且必须是相对于 Window 根节点的路径。", nodePath, nodePath));
                        return false;
                    }
                    string controlType;
                    var existingSameNode = draft.Bindings.FirstOrDefault(b => string.Equals(b.NodePath, nodePath, StringComparison.Ordinal));
                    if (!string.IsNullOrWhiteSpace(op.ControlType))
                        controlType = op.ControlType!.Trim();
                    else if (existingSameNode != null)
                        controlType = existingSameNode.ControlType;
                    else if (allNodes.TryGetValue(nodePath, out var discovered))
                        controlType = discovered.ControlType;
                    else
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            $"场景中找不到受支持的节点 '{nodePath}'。", nodePath, nodePath));
                        return false;
                    }

                    var effectiveKind = op.Kind ?? (!string.IsNullOrWhiteSpace(op.Target) ? GodotDesignerBindingKind.Data : (GodotDesignerBindingKind?)null);
                    var isBuiltIn = GodotDesignerControlCatalog.IsSupportedControl(controlType);
                    var isExplicitData = effectiveKind == GodotDesignerBindingKind.Data &&
                                         !string.IsNullOrWhiteSpace(op.Target) &&
                                         controlType != "AUIComponent" &&
                                         GodotDesignerControlCatalog.IsValidExplicitControlType(controlType);
                    if (!isBuiltIn && !isExplicitData)
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD104",
                            $"不支持的控件类型 '{controlType}'。", nodePath, nodePath));
                        return false;
                    }

                    var nodeName = nodePath.Split('/').Last();
                    GodotDesignerBindingEntry entry;
                    if (isBuiltIn)
                    {
                        entry = GodotDesignerControlCatalog.CreateDefaultEntry(nodePath, nodeName, controlType);
                    }
                    else
                    {
                        entry = new GodotDesignerBindingEntry
                        {
                            NodePath = nodePath,
                            ControlType = controlType,
                            FieldName = GodotDesignerControlCatalog.DefaultFieldName(nodeName),
                            Kind = GodotDesignerBindingKind.Data,
                            MemberName = EditorNaming.DefaultViewMemberName(nodeName),
                            DataType = "string",
                            Mode = GodotDesignerBindMode.OneWay,
                        };
                    }
                    if (existingSameNode != null && op.FieldName == null)
                        entry.FieldName = existingSameNode.FieldName;
                    // Adding an explicit target on a Button or existing control defaults to Data.
                    if (!op.Kind.HasValue && !string.IsNullOrWhiteSpace(op.Target))
                        entry.Kind = GodotDesignerBindingKind.Data;
                    if (!TryApplyEntryOverrides(entry, op, errors, nodePath))
                        return false;

                    var newKey = entry.EffectiveTargetKey();
                    if (draft.Bindings.Any(b => string.Equals(b.NodePath, nodePath, StringComparison.Ordinal) &&
                        string.Equals(b.EffectiveTargetKey(), newKey, StringComparison.Ordinal)))
                    {
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD103",
                            $"节点 '{nodePath}' 的目标 '{newKey}' 已存在绑定，请使用 set 更新。", nodePath, nodePath));
                        return false;
                    }
                    draft.Bindings.Add(entry);
                    return true;
                }
                case "set":
                {
                    var nodePath = (op!.NodePath ?? string.Empty).Trim();
                    var index = FindMatchingBindingIndex(draft.Bindings, nodePath, op.MatchTarget, op.Target, op.Kind, out var matchError);
                    if (index < 0)
                    {
                        errorCode = matchError == "ambiguous" ? "validation_failed" : "missing_binding";
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            matchError == "ambiguous"
                                ? $"节点 '{nodePath}' 存在多条绑定，请通过 matchTarget（或 target/kind）指定目标。"
                                : $"找不到节点 '{nodePath}' 的现有绑定。",
                            nodePath, nodePath));
                        return false;
                    }
                    var entry = draft.Bindings[index];
                    if (!string.IsNullOrWhiteSpace(op.ControlType))
                        entry.ControlType = op.ControlType!.Trim();
                    if (!TryApplyEntryOverrides(entry, op, errors, nodePath))
                        return false;
                    return true;
                }
                case "remove":
                {
                    var nodePath = (op!.NodePath ?? string.Empty).Trim();
                    var index = FindMatchingBindingIndex(draft.Bindings, nodePath, op.MatchTarget, op.Target, op.Kind, out var matchError);
                    if (index < 0)
                    {
                        errorCode = matchError == "ambiguous" ? "validation_failed" : "missing_binding";
                        errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD105",
                            matchError == "ambiguous"
                                ? $"节点 '{nodePath}' 存在多条绑定，请通过 matchTarget（或 target/kind）指定要移除的目标。"
                                : $"找不到要移除的绑定 '{nodePath}'。",
                            nodePath, nodePath));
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
                                    $"批量匹配找不到受支持的节点 '{path}'。", path, path));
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

        private static int FindMatchingBindingIndex(
            List<GodotDesignerBindingEntry> bindings,
            string nodePath,
            string? matchTarget,
            string? fallbackTarget,
            GodotDesignerBindingKind? kind,
            out string error)
        {
            error = "missing";
            var candidates = new List<int>();
            for (var i = 0; i < bindings.Count; i++)
            {
                if (!string.Equals(bindings[i].NodePath, nodePath, StringComparison.Ordinal))
                    continue;
                if (kind.HasValue && bindings[i].Kind != kind.Value)
                    continue;
                if (matchTarget != null && !MatchesTargetKey(bindings[i], matchTarget))
                    continue;
                candidates.Add(i);
            }
            if (candidates.Count == 1) return candidates[0];
            if (candidates.Count > 1 && matchTarget == null && fallbackTarget != null)
            {
                var narrowed = candidates.Where(i => MatchesTargetKey(bindings[i], fallbackTarget)).ToList();
                if (narrowed.Count == 1) return narrowed[0];
            }
            if (candidates.Count > 1) error = "ambiguous";
            return -1;
        }

        private static bool MatchesTargetKey(GodotDesignerBindingEntry entry, string rawKey)
        {
            var key = rawKey.Trim();
            var entryKey = entry.EffectiveTargetKey();
            return string.Equals(entry.Target ?? string.Empty, key, StringComparison.Ordinal) ||
                   string.Equals(entryKey, key, StringComparison.Ordinal) ||
                   (key.Length == 0 && !entry.HasExplicitTarget && entry.Kind == GodotDesignerBindingKind.Data);
        }

        private static bool TryApplyEntryOverrides(GodotDesignerBindingEntry entry, GodotUiBindOperation op,
            List<GodotDesignerDiagnostic> errors, string nodePath)
        {
            if (op.Map != null && op.Map.Any(m => m == null || m.Value == null))
            {
                errors.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, "OBFD124",
                    $"节点 '{nodePath}' 的 Map 包含空条目或缺少 Value。", nodePath, nodePath));
                return false;
            }
            if (op.ClearTransforms)
            {
                entry.Format = null;
                entry.Invert = false;
                entry.TrueValue = null;
                entry.FalseValue = null;
                entry.Map = null;
                entry.DefaultValue = null;
                entry.Converter = null;
                entry.ConvertBack = null;
                entry.ConverterType = null;
            }
            if (op.FieldName != null) entry.FieldName = op.FieldName.Trim();
            if (op.Kind.HasValue) entry.Kind = op.Kind.Value;
            if (op.MemberName != null) entry.MemberName = op.MemberName.Trim();
            if (op.DataType != null) entry.DataType = op.DataType.Trim();
            if (op.Mode.HasValue) entry.Mode = op.Mode.Value;
            if (op.Target != null) entry.Target = GodotDesignerControlCatalog.EmptyToNull(op.Target);
            if (op.Format != null) entry.Format = op.Format.Length == 0 ? null : op.Format;
            if (op.Invert.HasValue) entry.Invert = op.Invert.Value;
            if (op.TrueValue != null) entry.TrueValue = op.TrueValue.Clone();
            if (op.FalseValue != null) entry.FalseValue = op.FalseValue.Clone();
            if (op.Map != null) entry.Map = op.Map.Count == 0 ? null : op.Map.Select(m => m.Clone()).ToList();
            if (op.DefaultValue != null) entry.DefaultValue = op.DefaultValue.Clone();
            if (op.Converter != null) entry.Converter = GodotDesignerControlCatalog.EmptyToNull(op.Converter);
            if (op.ConvertBack != null) entry.ConvertBack = GodotDesignerControlCatalog.EmptyToNull(op.ConvertBack);
            if (op.ConverterType != null) entry.ConverterType = GodotDesignerControlCatalog.EmptyToNull(op.ConverterType);
            if (op.IsAsync.HasValue) entry.IsAsync = op.IsAsync.Value;
            if (op.CommandParameterType != null)
                entry.CommandParameterType = GodotDesignerControlCatalog.EmptyToNull(op.CommandParameterType);
            if (op.AllowConcurrentExecutions.HasValue) entry.AllowConcurrentExecutions = op.AllowConcurrentExecutions.Value;
            if (op.CancelOnClose.HasValue) entry.CancelOnClose = op.CancelOnClose.Value;
            if (op.CanExecute != null) entry.CanExecute = GodotDesignerControlCatalog.EmptyToNull(op.CanExecute);
            if (op.CanExecuteDependsOn != null)
            {
                var deps = op.CanExecuteDependsOn.Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => v.Trim()).Distinct(StringComparer.Ordinal).ToList();
                entry.CanExecuteDependsOn = deps.Count == 0 ? null : deps;
            }
            return true;
        }

        private static object[] FormatMembers(GodotDesignerGenerationResult result) =>
            result.Members
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p =>
                {
                    var refreshHint = !p.Value.Command && p.Value.Observability == ViewDeclarations.ObservabilityKind.Unobservable
                        ? GodotDesignerControlCatalog.FormatUnobservableHint(p.Key, result.NotifyPropertySources)
                        : null;
                    return (object)new
                    {
                        name = p.Key,
                        type = p.Value.Type,
                        command = p.Value.Command,
                        writable = p.Value.Writable,
                        readable = p.Value.Readable,
                        observability = p.Value.Observability.ToString(),
                        refreshHint,
                        parameterType = p.Value.ParameterType,
                        isAsync = p.Value.IsAsync,
                        canExecute = p.Value.CanExecute,
                        notifyCanExecuteChangedFor = p.Value.NotifyCanExecuteChangedFor,
                        notifyPropertyChangedFor = p.Value.NotifyPropertyChangedFor,
                    };
                })
                .ToArray();

        private static object[] FormatDiagnostics(IReadOnlyList<GodotDesignerDiagnostic> diagnostics) =>
            diagnostics.Select(d => (object)new
            {
                severity = d.Severity.ToString(),
                code = d.Code,
                message = d.Message,
                target = d.Target,
                nodePath = d.NodePath,
                bindingIndex = d.BindingIndex,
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
