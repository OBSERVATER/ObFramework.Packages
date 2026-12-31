#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ObFramework.Editor.Core;
using ObFramework.GodotEditor.Designer;

[Tool]
public partial class ObfGodotEditor : EditorPlugin, ISerializationListener
{
    private const string Menu = "OBF: Generate UI";
    private const string DesignerMenu = "OBF: UI Designer";
    private const string TablePath = "res://obf-ui.json";
    private ObfUiDesignerDock? _designerDock;
    private static readonly Dictionary<string, string> Controls = new(StringComparer.Ordinal)
    {
        ["RichTextLabel"] = "RichTextLabel", ["TextEdit"] = "TextEdit",
        ["Label"] = "Label", ["Button"] = "Button", ["LineEdit"] = "LineEdit",
        ["CheckBox"] = "CheckBox", ["CheckButton"] = "CheckButton",
        ["HSlider"] = "HSlider", ["VSlider"] = "VSlider"
    };

    public override void _EnterTree()
    {
        AddToolMenuItem(Menu, Callable.From(Generate));
        AddToolMenuItem(DesignerMenu, Callable.From(OpenDesigner));
        AttachDesignerDock();
#if !OBF_NO_EDITOR_STATUS
        StartStatus();
#endif
    }

    public override void _ExitTree()
    {
#if !OBF_NO_EDITOR_STATUS
        StopStatus();
#endif
        DetachDesignerDock();
        RemoveToolMenuItem(DesignerMenu);
        RemoveToolMenuItem(Menu);
    }

    private void AttachDesignerDock()
    {
        if (_designerDock != null && GodotObject.IsInstanceValid(_designerDock))
        {
            _designerDock.AttachPlugin(this);
            return;
        }
        _designerDock = new ObfUiDesignerDock();
        AddDock(_designerDock);
        _designerDock.AttachPlugin(this);
    }

    private void DetachDesignerDock()
    {
        var dock = _designerDock;
        _designerDock = null;
        if (dock == null || !GodotObject.IsInstanceValid(dock))
            return;
        dock.DetachPlugin();
        RemoveDock(dock);
        dock.QueueFree();
    }

    private void OpenDesigner()
    {
        AttachDesignerDock();
        _designerDock?.Open();
        _designerDock?.MakeVisible();
    }

#if !OBF_NO_EDITOR_STATUS
    private ObFramework.Editor.Status.EditorStatusHost? _status;
    private ObfGodotUiBridge? _uiBridge;
    private ObFramework.Editor.Status.EditorUiBridgeHost? _uiBridgeHost;
    private volatile string _state = "idle";

    // Read engine APIs and run UI bridge mutations on the editor thread only.
    public override void _Process(double delta)
    {
        UpdateStatus();
        _uiBridge?.DrainQueue();
    }

    private void UpdateStatus() => _state = EditorInterface.Singleton.IsPlayingScene() ? "playing" : "idle";

    private void StartStatus()
    {
        if (_status != null) return;
        try
        {
            UpdateStatus();
            var root = ProjectSettings.GlobalizePath("res://");
            _uiBridge = new ObfGodotUiBridge(() => _designerDock, () => root);
            _status = new ObFramework.Editor.Status.EditorStatusHost(
                root, "godot", () => _state,
                (instance, handlers) =>
                {
                    _uiBridgeHost = new ObFramework.Editor.Status.EditorUiBridgeHost(instance, _uiBridge.Enqueue);
                    _uiBridgeHost.Attach(handlers);
                });
        }
        catch (Exception error)
        {
            StopStatus();
            GD.PushWarning("OBF editor status unavailable (" + error.GetType().Name + ").");
        }
    }

    private void StopStatus()
    {
        var bridge = _uiBridge;
        _uiBridge = null;
        _uiBridgeHost = null;
        bridge?.Stop();
        var status = _status;
        _status = null;
        try { status?.Dispose(); }
        catch (Exception error) { GD.PushWarning("OBF editor status cleanup failed (" + error.GetType().Name + ")."); }
    }

    private sealed class ObfGodotUiBridge
    {
        private sealed class PendingWork
        {
            public PendingWork(string action, string payloadJson, CancellationToken ct,
                TaskCompletionSource<ObFramework.Editor.Status.EditorUiOperationResult> completion)
            {
                Action = action;
                PayloadJson = payloadJson;
                Ct = ct;
                Completion = completion;
            }

            public string Action { get; }
            public string PayloadJson { get; }
            public CancellationToken Ct { get; }
            public TaskCompletionSource<ObFramework.Editor.Status.EditorUiOperationResult> Completion { get; }
        }

        private sealed class GodotScenePort : IGodotUiScenePort
        {
            private readonly Func<ObfUiDesignerDock?> _getDock;
            private readonly Func<string> _getProjectRoot;

            public GodotScenePort(Func<ObfUiDesignerDock?> getDock, Func<string> getProjectRoot)
            {
                _getDock = getDock;
                _getProjectRoot = getProjectRoot;
            }

            public string ProjectRoot => _getProjectRoot();

            public bool TryResolveTarget(string? scenePath, string? windowPath, bool allowOpen,
                out GodotUiTarget? target, out string errorCode, out string message)
            {
                target = null;
                errorCode = string.Empty;
                message = string.Empty;

                var sceneRoot = EditorInterface.Singleton.GetEditedSceneRoot();
                if (!string.IsNullOrWhiteSpace(scenePath))
                {
                    var normalized = scenePath!.Trim().Replace('\\', '/');
                    if (!normalized.StartsWith("res://", StringComparison.Ordinal) ||
                        !normalized.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
                        !UISetupPaths.TryNormalizeModuleRelative(normalized.Substring(6), "scene path", out var relativeScene, out _) ||
                        relativeScene.Contains(':'))
                    {
                        errorCode = "invalid_request";
                        message = $"Invalid scene path '{scenePath}'. Expected a safe res://*.tscn path.";
                        return false;
                    }
                    normalized = "res://" + relativeScene;
                    var projectRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ProjectRoot));
                    var diskPath = Path.GetFullPath(ProjectSettings.GlobalizePath(normalized));
                    if (!IsPathWithinRoot(projectRoot, diskPath) || HasReparsePointBetween(projectRoot, diskPath))
                    {
                        errorCode = "invalid_request";
                        message = $"Scene path '{normalized}' escapes the project directory.";
                        return false;
                    }
                    if (!File.Exists(diskPath))
                    {
                        errorCode = "missing_scene";
                        message = $"Scene file does not exist: '{normalized}'.";
                        return false;
                    }
                    var activePath = sceneRoot != null && GodotObject.IsInstanceValid(sceneRoot)
                        ? sceneRoot.SceneFilePath ?? string.Empty
                        : string.Empty;
                    if (!string.Equals(activePath, normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!allowOpen)
                        {
                            errorCode = "scene_not_open";
                            message = $"Scene '{normalized}' is not the active edited scene. Open it in Godot or set \"openScene\": true in --spec.";
                            return false;
                        }
                        EditorInterface.Singleton.OpenSceneFromPath(normalized);
                        sceneRoot = EditorInterface.Singleton.GetEditedSceneRoot();
                        activePath = sceneRoot != null && GodotObject.IsInstanceValid(sceneRoot)
                            ? sceneRoot.SceneFilePath ?? string.Empty
                            : string.Empty;
                        if (!string.Equals(activePath, normalized, StringComparison.OrdinalIgnoreCase))
                        {
                            errorCode = "missing_scene";
                            message = $"Failed to open scene '{normalized}' in the Godot editor.";
                            return false;
                        }
                    }
                }

                if (sceneRoot == null || !GodotObject.IsInstanceValid(sceneRoot))
                {
                    errorCode = "no_open_scene";
                    message = "No scene is currently open in the Godot editor.";
                    return false;
                }

                Node? windowNode;
                if (!string.IsNullOrWhiteSpace(windowPath))
                {
                    var wp = windowPath!.Trim();
                    windowNode = wp == "." ? sceneRoot : sceneRoot.GetNodeOrNull(wp);
                    if (windowNode == null || !GodotObject.IsInstanceValid(windowNode) ||
                        (windowNode != sceneRoot && !sceneRoot.IsAncestorOf(windowNode)) ||
                        (windowNode is not Control && !windowNode.HasMeta(GodotDesignerMetadataCodec.MetadataKey)))
                    {
                        errorCode = "missing_window";
                        message = $"Window/component node '{wp}' was not found or is not a Control node.";
                        return false;
                    }
                }
                else
                {
                    var candidates = new List<Node>();
                    ObFramework.GodotEditor.GodotUiControlResolver.CollectWindowCandidates(sceneRoot, candidates);
                    windowNode = candidates.FirstOrDefault(n => n.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
                        ?? candidates.FirstOrDefault();
                    if (windowNode == null || !GodotObject.IsInstanceValid(windowNode))
                    {
                        errorCode = "missing_window";
                        message = "Active scene contains no Control window/component candidate.";
                        return false;
                    }
                }

                var rawMeta = windowNode.HasMeta(GodotDesignerMetadataCodec.MetadataKey)
                    ? windowNode.GetMeta(GodotDesignerMetadataCodec.MetadataKey).AsString()
                    : null;
                var relWindow = windowNode == sceneRoot ? "." : sceneRoot.GetPathTo(windowNode).ToString();
                var allNodes = ObFramework.GodotEditor.GodotUiControlResolver.CollectAllSupportedNodes(windowNode);
                target = new GodotUiTarget(
                    sceneRoot.SceneFilePath ?? string.Empty,
                    relWindow,
                    windowNode.Name.ToString(),
                    rawMeta,
                    allNodes,
                    cfg => ObFramework.GodotEditor.GodotUiControlResolver.CollectSnapshot(windowNode, cfg),
                    windowNode);
                return true;
            }

            public bool TrySaveMetadata(GodotUiTarget target, string json, bool saveScene,
                out string errorCode, out string message)
            {
                errorCode = string.Empty;
                message = string.Empty;
                if (target.NativeHandle is not Node node || !GodotObject.IsInstanceValid(node))
                {
                    errorCode = "missing_window";
                    message = "Target window node is no longer valid.";
                    return false;
                }

                bool hadBefore = node.HasMeta(GodotDesignerMetadataCodec.MetadataKey);
                Variant before = hadBefore ? node.GetMeta(GodotDesignerMetadataCodec.MetadataKey) : default;

                try
                {
                    node.SetMeta(GodotDesignerMetadataCodec.MetadataKey, json);
                    if (saveScene)
                    {
                        var err = EditorInterface.Singleton.SaveScene();
                        if (err != Error.Ok)
                        {
                            RestoreMeta(node, hadBefore, before);
                            errorCode = "io_error";
                            message = $"Failed to save scene metadata (Godot error: {err}). Original metadata restored.";
                            return false;
                        }
                    }
                    else
                    {
                        EditorInterface.Singleton.MarkSceneAsUnsaved();
                    }
                }
                catch (Exception ex)
                {
                    RestoreMeta(node, hadBefore, before);
                    errorCode = "io_error";
                    message = $"Failed to update scene metadata: {ex.Message}";
                    return false;
                }

                // Refresh UI outside the rollback block so a dock refresh error cannot revert a saved scene.
                try { _getDock()?.RefreshFromExternalChange(node); }
                catch (Exception ex) { GD.PushWarning($"OBF UI dock refresh failed ({ex.GetType().Name})."); }
                return true;
            }

            private static bool IsPathWithinRoot(string root, string candidate)
            {
                var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var prefix = root.EndsWith(Path.DirectorySeparatorChar) || root.EndsWith(Path.AltDirectorySeparatorChar)
                    ? root
                    : root + Path.DirectorySeparatorChar;
                return candidate.StartsWith(prefix, comparison);
            }

            private static bool HasReparsePointBetween(string root, string path)
            {
                var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                for (var current = path; !string.IsNullOrEmpty(current) && !string.Equals(current, root, comparison);
                    current = Path.GetDirectoryName(current))
                {
                    try
                    {
                        if (File.Exists(current) || Directory.Exists(current))
                        {
                            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                                return true;
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        return true;
                    }
                }
                return false;
            }

            public void NotifyGenerated(GodotUiTarget target, bool anyModified)
            {
                if (anyModified)
                    EditorInterface.Singleton.GetResourceFilesystem().Scan();
                if (target.NativeHandle is Node node && GodotObject.IsInstanceValid(node))
                    _getDock()?.RefreshFromExternalChange(node);
            }

            private static void RestoreMeta(Node node, bool hadBefore, Variant before)
            {
                if (!GodotObject.IsInstanceValid(node))
                    return;
                if (hadBefore)
                    node.SetMeta(GodotDesignerMetadataCodec.MetadataKey, before);
                else if (node.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
                    node.RemoveMeta(GodotDesignerMetadataCodec.MetadataKey);
            }
        }

        private readonly object _gate = new object();
        private readonly Queue<PendingWork> _queue = new Queue<PendingWork>();
        private readonly GodotScenePort _scenePort;
        private readonly Callable _drainCallable;
        private volatile bool _accepting = true;

        public ObfGodotUiBridge(Func<ObfUiDesignerDock?> getDock, Func<string> getProjectRoot)
        {
            _scenePort = new GodotScenePort(getDock, getProjectRoot);
            _drainCallable = Callable.From(DrainQueue);
        }

        public Task<ObFramework.Editor.Status.EditorUiOperationResult> Enqueue(
            string action, string payloadJson, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
                return Task.FromResult(new ObFramework.Editor.Status.EditorUiOperationResult(false, "editor_closing",
                    "{\"message\":\"Editor is closing or reloading.\"}"));

            var tcs = new TaskCompletionSource<ObFramework.Editor.Status.EditorUiOperationResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                if (!_accepting)
                    return Task.FromResult(new ObFramework.Editor.Status.EditorUiOperationResult(false, "editor_closing",
                        "{\"message\":\"Editor is closing or reloading.\"}"));
                _queue.Enqueue(new PendingWork(action, payloadJson, ct, tcs));
            }

            try { _drainCallable.CallDeferred(); }
            catch (ObjectDisposedException) { }
            return tcs.Task;
        }

        public void DrainQueue()
        {
            List<PendingWork>? batch = null;
            lock (_gate)
            {
                if (!_accepting || _queue.Count == 0)
                    return;
                batch = new List<PendingWork>(_queue.Count);
                while (_queue.Count > 0)
                    batch.Add(_queue.Dequeue());
            }

            foreach (var item in batch)
            {
                if (!_accepting)
                {
                    item.Completion.TrySetResult(new ObFramework.Editor.Status.EditorUiOperationResult(false, "editor_closing",
                        "{\"message\":\"Editor is closing or reloading.\"}"));
                    continue;
                }
                if (item.Ct.IsCancellationRequested)
                {
                    item.Completion.TrySetCanceled(item.Ct);
                    continue;
                }
                try
                {
                    var outcome = GodotDesignerBridge.Handle(item.Action, item.PayloadJson, _scenePort);
                    item.Completion.TrySetResult(
                        new ObFramework.Editor.Status.EditorUiOperationResult(outcome.Ok, outcome.ErrorCode, outcome.PayloadJson));
                }
                catch (Exception)
                {
                    item.Completion.TrySetResult(
                        new ObFramework.Editor.Status.EditorUiOperationResult(false, "internal_error",
                            "{\"message\":\"Editor UI operation failed.\"}"));
                }
            }
        }

        public void Stop()
        {
            List<PendingWork>? pending = null;
            lock (_gate)
            {
                _accepting = false;
                if (_queue.Count > 0)
                {
                    pending = new List<PendingWork>(_queue.Count);
                    while (_queue.Count > 0)
                        pending.Add(_queue.Dequeue());
                }
            }

            if (pending == null)
                return;
            foreach (var item in pending)
                item.Completion.TrySetResult(new ObFramework.Editor.Status.EditorUiOperationResult(false, "editor_closing",
                    "{\"message\":\"Editor is closing or reloading.\"}"));
        }
    }
#endif

    public void OnBeforeSerialize()
    {
        DetachDesignerDock();
#if !OBF_NO_EDITOR_STATUS
        _state = "reloading";
        StopStatus();
#endif
    }

    public void OnAfterDeserialize()
    {
        if (IsInsideTree()) AttachDesignerDock();
#if !OBF_NO_EDITOR_STATUS
        if (IsInsideTree()) StartStatus();
#endif
    }

    private void Generate()
    {
        try
        {
            var root = ProjectSettings.GlobalizePath("res://");
            var setup = ReadSetup(root);
            var table = JsonSerializer.Deserialize<BindingTable>(File.ReadAllText(ProjectSettings.GlobalizePath(TablePath)),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("Empty UI table.");
            if (!EditorNaming.IsValidNamespace(table.RegistryNamespace)) throw new InvalidDataException("Invalid registry namespace.");
            var output = ResolvePath(root, setup.ScriptOutputRoot);
            var registrations = new List<UIRegistryResolvedEntry>();
            var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var seenViews = new HashSet<string>(StringComparer.Ordinal);
            var seenScenes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var window in table.Windows)
            {
                Validate(window);
                var view = Qualify(window.Namespace, window.View);
                var vc = Qualify(window.Namespace, window.Window);
                if (!seenViews.Add(view) || !seenScenes.Add(window.Scene))
                    throw new InvalidDataException($"Duplicate View or scene: {view}, {window.Scene}");
                if (!window.Scene.StartsWith("res://", StringComparison.Ordinal) || !window.Scene.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Invalid scene: {window.Scene}");
                var sceneFile = ResolvePath(root, window.Scene.Substring(6));
                if (!File.Exists(sceneFile)) throw new FileNotFoundException("UI scene does not exist.", sceneFile);
                var directory = Path.Combine(output, window.Namespace.Replace('.', Path.DirectorySeparatorChar));
                var path = Path.Combine(directory, window.Window + ".cs");
                if (window.GenerateWindow && !pending.TryAdd(path, BuildWindow(window)))
                    throw new InvalidDataException($"Duplicate window output: {path}");
                registrations.Add(new UIRegistryResolvedEntry(view, vc, window.View, window.Scene));
            }
            var registry = Path.Combine(output, "GeneratedUIRegistry.g.cs");
            if (pending.ContainsKey(registry)) throw new InvalidDataException("Registry path collides with window output.");
            foreach (var pair in pending)
            {
                if (File.Exists(pair.Key)) { GD.Print($"OBF: kept existing {pair.Key}"); continue; }
                Write(pair.Key, pair.Value);
            }
            var source = UIRegistryEmitter.BuildSource(table.RegistryNamespace, "GeneratedUIRegistry", "RegisterAll",
                "ObFramework.Plugins.UI.UIViewRegistry", registrations, "Godot", "Project/Tools/OBF: Generate UI");
            if (!File.Exists(registry) || File.ReadAllText(registry) != source) Write(registry, source);
            EditorInterface.Singleton.GetResourceFilesystem().Scan();
            GD.Print($"OBF: {registrations.Count} UI registrations generated. Build, attach the window script, and assign exports in Inspector.");
        }
        catch (Exception error) { GD.PushError(error.ToString()); }
    }

    private static string BuildWindow(WindowSpec w)
    {
        var sb = new StringBuilder();
        sb.AppendLine("using Godot;").AppendLine("using ObFramework.Core;")
            .AppendLine("using ObFramework.Plugins.UI;").AppendLine("using ObFramework.Plugins.Godot.UI;")
            .AppendLine("using ObFramework.Core.ViewBinding;").AppendLine("using ObFramework.Plugins.UI.Controls;");
        if (w.Namespace.Length > 0) sb.AppendLine($"namespace {w.Namespace}").AppendLine("{");
        sb.AppendLine($"[BindView(typeof({w.View}), typeof(global::{w.Contract}))]")
            .AppendLine($"public partial class {w.Window} : AUIWindow, global::{w.Contract}").AppendLine("{")
            .AppendLine($"    public override IArchitecture GetArchitecture() => global::{w.Architecture}.Interface;")
            .AppendLine($"    public override EUILevel Level => EUILevel.{w.Level};");
        foreach (var b in w.Bindings)
        {
            sb.AppendLine("    [Export]");
            if (b.Command)
                sb.AppendLine($"    [UIBindCommand(nameof({w.View}.{b.Member}))]");
            else
            {
                sb.Append($"    [UIBindData(nameof({w.View}.{b.Member})");
                if (b.TwoWay) sb.Append(", Mode = UIBindMode.TwoWay");
                if (b.Format != null) sb.Append(", Format = ").Append(EditorNaming.ToCSharpStringLiteral(b.Format));
                sb.AppendLine(")]");
            }
            sb.AppendLine($"    private {Controls[b.Control]} {b.Field} = null!;");
        }
        sb.AppendLine("}");
        if (w.Namespace.Length > 0) sb.AppendLine("}");
        return sb.ToString();
    }

    private static void Validate(WindowSpec w)
    {
        if (!EditorNaming.IsValidNamespace(w.Namespace) || !EditorNaming.IsValidIdentifier(w.View) ||
            !EditorNaming.IsValidIdentifier(w.Window) || !EditorNaming.IsValidQualifiedName(w.Contract) ||
            !EditorNaming.IsValidQualifiedName(w.Architecture) || w.View == w.Window ||
            !EditorNaming.TryNormalizeLevel(w.Level, out var level))
            throw new InvalidDataException($"Invalid window definition: {w.Window}");
        w.Level = level;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in w.Bindings)
        {
            if (!Controls.ContainsKey(b.Control) || !EditorNaming.IsValidIdentifier(b.Field) ||
                !fields.Add(b.Field) || !EditorNaming.IsValidIdentifier(b.Member) ||
                (b.Command && (b.Control == "Label" || b.TwoWay || b.Format != null || !b.Member.EndsWith("Command", StringComparison.Ordinal))) ||
                (!b.Command && (b.Control == "Button" || (b.Control == "Label" && b.TwoWay))))
                throw new InvalidDataException($"Invalid binding: {w.Window}.{b.Field}");
        }
    }

    private static GodotSetup ReadSetup(string root)
    {
        var path = Path.Combine(root, "setup.json");
        if (!File.Exists(path)) return new GodotSetup();
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        if (json.RootElement.TryGetProperty("modules", out var modules) && modules.TryGetProperty("godot", out var godot))
            return JsonSerializer.Deserialize<GodotSetup>(godot.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new GodotSetup();
        return new GodotSetup();
    }

    private static string ResolvePath(string root, string relative)
    {
        if (!UISetupPaths.TryNormalizeModuleRelative(relative, "Godot path", out var normalized, out var error))
            throw new InvalidDataException(error);
        return Path.Combine(root, normalized);
    }
    private static string Qualify(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
    private static void Write(string path, string source)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source, new UTF8Encoding(false));
    }

    public sealed class GodotSetup { public string ScriptOutputRoot { get; set; } = "Generated/UI"; }
    public sealed class BindingTable
    {
        public string RegistryNamespace { get; set; } = "Game.Generated.UI";
        public List<WindowSpec> Windows { get; set; } = new();
    }
    public sealed class WindowSpec
    {
        public string Namespace { get; set; } = "";
        public string View { get; set; } = "";
        public string Window { get; set; } = "";
        public string Contract { get; set; } = "";
        public string Architecture { get; set; } = "";
        public string Level { get; set; } = "Common";
        public string Scene { get; set; } = "";
        public bool GenerateWindow { get; set; } = true;
        public List<BindingSpec> Bindings { get; set; } = new();
    }
    public sealed class BindingSpec
    {
        public string Control { get; set; } = "";
        public string Field { get; set; } = "";
        public string Member { get; set; } = "";
        public bool Command { get; set; }
        public bool TwoWay { get; set; }
        public string? Format { get; set; }
    }
}
#endif
