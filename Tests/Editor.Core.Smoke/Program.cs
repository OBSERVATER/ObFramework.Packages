using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using ObFramework.Editor.Core;
using ObFramework.GodotEditor.Designer;

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException(description);
}

Check(EditorNaming.IsValidNamespace("Game.UI") && !EditorNaming.IsValidNamespace("Game.class"), "C# names");
Check(UISetupPaths.TryNormalizeModuleRelative(@"Generated\./UI", "Output", out var path, out _)
    && path == "Generated/UI", "Output normalization");
Check(!UISetupPaths.TryNormalizeModuleRelative("UI/../Assets", "Output", out _, out _), "Escaping output");

const string registry = "ObFramework.Plugins.UI.UIViewRegistry";
var entries = new[] { new UIRegistryResolvedEntry("Game.ShopView", "Game.ShopWindow", "ShopView", "res://Shop.tscn") };
var godot = UIRegistryEmitter.BuildSource("Game.UI", "Registry", "RegisterAll", registry, entries,
    "Godot", "Project/Tools/OBF: Generate UI");
Check(godot.Contains("adapter.Register<global::Game.ShopView, global::Game.ShopWindow>(\"res://Shop.tscn\");")
    && !godot.Contains("Unity") && godot.Contains("Project/Tools/OBF: Generate UI"), "Godot registry");
var unity = UIRegistrySourceGenerator.BuildSource("Game.UI", "Registry", "RegisterAll", registry,
    Array.Empty<UIRegistryResolvedEntry>());
Check(unity.Contains("Unity Editor tooling") && unity.Contains("rerun Tools/OBF/UI/Generate UI Registry.")
    && !unity.Contains("adapter.Register<"), "Empty Unity registry");
Check(!EditorTemplateGenerator.Generate(new EditorGenerationRequest()).Success, "Invalid Unity template request");

// --- Godot UI Designer smoke tests ---
var config = new GodotDesignerConfig
{
    Namespace = "Game.UI",
    ViewName = "PlayerView",
    WindowName = "PlayerWindow",
    ContractName = "IPlayerContract",
    ArchitectureType = "Game.GameArchitecture",
    Level = "Common",
    ScriptDirectory = "UI/Player",
    Bindings = new List<GodotDesignerBindingEntry>
    {
        new()
        {
            NodePath = "VBox/PlayerNameInput",
            ControlType = "LineEdit",
            FieldName = "_playerNameInput",
            Kind = GodotDesignerBindingKind.Data,
            MemberName = "PlayerName",
            DataType = "string",
            Mode = GodotDesignerBindMode.TwoWay,
        },
        new()
        {
            NodePath = "VBox/PlayerNameLabel",
            ControlType = "Label",
            FieldName = "_playerNameLabel",
            Kind = GodotDesignerBindingKind.Data,
            MemberName = "PlayerName",
            DataType = "string",
            Mode = GodotDesignerBindMode.OneWay,
        },
        new()
        {
            NodePath = "VBox/VolumeSlider",
            ControlType = "HSlider",
            FieldName = "_volumeSlider",
            Kind = GodotDesignerBindingKind.Data,
            MemberName = "Volume",
            DataType = "float",
            Mode = GodotDesignerBindMode.TwoWay,
        },
        new()
        {
            NodePath = "VBox/SubmitButton",
            ControlType = "Button",
            FieldName = "_submitButton",
            Kind = GodotDesignerBindingKind.Command,
            MemberName = "SubmitCommand",
        },
    },
};

// 1. Metadata serialization round-trip & determinism
var json1 = GodotDesignerMetadataCodec.Serialize(config);
var json2 = GodotDesignerMetadataCodec.Serialize(config);
Check(json1 == json2, "Metadata serialization must be deterministic.");
Check(GodotDesignerMetadataCodec.TryDeserialize(json1, out var decoded, out var decodeError), $"Metadata decode failed: {decodeError}");
Check(decoded.ViewName == "PlayerView" && decoded.Bindings.Count == 4, "Decoded config mismatch.");
Check(decoded.Bindings[0].Mode == GodotDesignerBindMode.TwoWay && decoded.Bindings[1].Mode == GodotDesignerBindMode.OneWay, "Decoded bind mode mismatch.");
Check(!GodotDesignerMetadataCodec.TryDeserialize("{\"version\":999}", out _, out _), "Future version must be rejected.");
Check(!GodotDesignerMetadataCodec.TryDeserialize("{not json", out _, out _), "Corrupt metadata JSON must be rejected.");

// 2. Scene node validation (valid + missing + retyped)
var sceneNodes = new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal)
{
    ["VBox/PlayerNameInput"] = new("VBox/PlayerNameInput", "LineEdit"),
    ["VBox/PlayerNameLabel"] = new("VBox/PlayerNameLabel", "Label"),
    ["VBox/VolumeSlider"] = new("VBox/VolumeSlider", "HSlider"),
    ["VBox/SubmitButton"] = new("VBox/SubmitButton", "Button"),
};
Check(!GodotDesignerValidator.HasErrors(GodotDesignerValidator.Validate(decoded, sceneNodes)), "Valid config must have no errors.");

var missingNodes = new Dictionary<string, GodotDesignerSceneNodeInfo>(sceneNodes) { };
missingNodes.Remove("VBox/PlayerNameLabel");
Check(GodotDesignerValidator.Validate(decoded, missingNodes).Any(d => d.Code == "OBFD105"), "Deleted node must be reported.");

var retypedNodes = new Dictionary<string, GodotDesignerSceneNodeInfo>(sceneNodes)
{
    ["VBox/PlayerNameLabel"] = new("VBox/PlayerNameLabel", "Button"),
};
Check(GodotDesignerValidator.Validate(decoded, retypedNodes).Any(d => d.Code == "OBFD106"), "Retyped node must be reported.");

// 3. Invalid binding diagnostics
var labelTwoWay = GodotDesignerMetadataCodec.Clone(config);
labelTwoWay.Bindings[1].Mode = GodotDesignerBindMode.TwoWay;
Check(GodotDesignerValidator.Validate(labelTwoWay).Any(d => d.Code == "OBFD115"), "Label TwoWay must fail.");

var duplicateTwoWay = GodotDesignerMetadataCodec.Clone(config);
duplicateTwoWay.Bindings[1].ControlType = "LineEdit";
duplicateTwoWay.Bindings[1].Mode = GodotDesignerBindMode.TwoWay;
Check(GodotDesignerValidator.Validate(duplicateTwoWay).Any(d => d.Code == "OBFD120"), "Duplicate TwoWay writer must fail.");

var typeMismatch = GodotDesignerMetadataCodec.Clone(config);
typeMismatch.Bindings[1].DataType = "int";
Check(GodotDesignerValidator.Validate(typeMismatch).Any(d => d.Code == "OBFD119"), "Shared property type conflict must fail.");

var buttonData = GodotDesignerMetadataCodec.Clone(config);
buttonData.Bindings[3].Kind = GodotDesignerBindingKind.Data;
Check(GodotDesignerValidator.Validate(buttonData).Any(d => d.Code == "OBFD113"), "Button Data binding must fail.");

var lowercaseProp = GodotDesignerMetadataCodec.Clone(config);
lowercaseProp.Bindings[0].MemberName = "playerName";
Check(GodotDesignerValidator.Validate(lowercaseProp).Any(d => d.Code == "OBFD114"), "Lowercase property name must fail.");

// 4. Deterministic code generation, shared property dedup & manual file protection
var gen1 = GodotDesignerCodeGenerator.Generate(config, "res://UI/Player/PlayerWindow.tscn", sceneNodes: sceneNodes);
Check(gen1.Success && gen1.Files.Count == 4, "First generation should succeed with 4 files.");
var viewGen = gen1.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated);
var windowGen = gen1.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowGenerated);
var viewManual = gen1.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewManual);
var windowManual = gen1.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowManual);

Check(!viewGen.Content.Contains("Godot") && !viewManual.Content.Contains("Godot"), "View layer must not reference Godot.");
Check(viewGen.Content.Split("private string _playerName").Length == 2, "Shared PlayerName property must be emitted once.");
Check(windowGen.Content.Contains("Mode = global::ObFramework.Plugins.UI.Controls.UIBindMode.TwoWay"), "LineEdit must be TwoWay.");
Check(windowGen.Content.Contains("GetNodeOrNull<global::Godot.Label>(\"VBox/PlayerNameLabel\")"), "Window must resolve controls by saved relative path.");

const string customView = "#nullable enable\nusing ObFramework.Plugins.UI;\nnamespace Game.UI {\npublic partial class PlayerView : AUIView {\n    [ObservableProperty] private string _playerName = \"custom\";\n    public void CustomBusiness() {}\n}\n}";
const string customWindow = "#nullable enable\nusing ObFramework.Plugins.Godot.UI;\nnamespace Game.UI {\npublic partial class PlayerWindow : AUIWindow {\n    public override void _Ready() { base._Ready(); }\n}\n}";
var existing = new GodotDesignerExistingSources
{
    ViewManualSource = customView,
    ViewGeneratedSource = viewGen.Content,
    WindowManualSource = customWindow,
    WindowGeneratedSource = windowGen.Content,
};
var gen2 = GodotDesignerCodeGenerator.Generate(config, "res://UI/Player/PlayerWindow.tscn", existing, sceneNodes);
Check(gen2.Success, "Second generation should succeed.");
var viewManual2 = gen2.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewManual);
var windowManual2 = gen2.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowManual);
var viewGen2 = gen2.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated);
var windowGen2 = gen2.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowGenerated);
Check(!viewManual2.IsModified && viewManual2.Content == customView, "View.cs must never be overwritten.");
Check(!windowManual2.IsModified && windowManual2.Content == customWindow, "Window.cs must never be overwritten.");
Check(!viewGen2.Content.Contains("private string _playerName"), "Existing manual PlayerName must be reused without duplication.");
Check(gen2.Diagnostics.Any(d => d.Code == "OBFD203"), "Reuse diagnostic must be emitted.");
Check(!windowGen2.Content.Contains("public override void _Ready()") && gen2.Diagnostics.Any(d => d.Code == "OBFD202"),
    "Manual _Ready() override must avoid duplicate _Ready() emission.");

// Re-running with identical generated content yields IsModified == false (no recompile loop).
existing.ViewManualSource = viewManual.Content;
existing.WindowManualSource = windowManual.Content;
var gen3 = GodotDesignerCodeGenerator.Generate(config, "res://UI/Player/PlayerWindow.tscn", existing, sceneNodes);
Check(gen3.Files.All(f => !f.IsModified), "Idempotent regeneration must mark all files unmodified.");

var detached = GodotDesignerMetadataCodec.Clone(config);
detached.Bindings.RemoveRange(2, 2);
var reduced = GodotDesignerCodeGenerator.Generate(detached, "res://UI/Player/PlayerWindow.tscn", existing, sceneNodes);
Check(reduced.Success && reduced.Diagnostics.Count(d => d.Code == "OBFD205") == 2, "Report retained View declarations.");
Check(!reduced.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).IsModified, "Unbinding must preserve shared data and commands.");
Check(reduced.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowGenerated).IsModified, "Remove local bindings.");

var collision = GodotDesignerMetadataCodec.Clone(config);
collision.WindowName = collision.ViewName.ToLowerInvariant();
var conflict = GodotDesignerCodeGenerator.Generate(collision, "res://UI/Player/PlayerWindow.tscn");
Check(!conflict.Success && conflict.Files.Count == 0 && conflict.Diagnostics.Any(d => d.Code == "OBFD005"), "Case-only file collisions must block generation.");

// Invalid config emits zero files.
var failed = GodotDesignerCodeGenerator.Generate(labelTwoWay, "res://UI/Player/PlayerWindow.tscn");
Check(!failed.Success && failed.Files.Count == 0, "Invalid generation must return no files.");

// The same business class can be split across independently named files and editor outputs.
GodotDesignerGenerationResult WithPartial(string declaration)
{
    var sources = new GodotDesignerExistingSources
    {
        ViewManualSource = "namespace Game.UI { public partial class PlayerView : AUIView {} }",
        AdditionalSources = new[] { "namespace Game.UI;\npublic partial class PlayerView {\n" + declaration + "\n}" },
    };
    return GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn", sources, sceneNodes);
}
var shared = WithPartial("""
    public PlayerView() : base() { string PlayerName = "local"; }
    // public int PlayerName;
    public class Other { public bool PlayerName; }
    public string Ignored => "public bool PlayerName;";
    [ObservableProperty] private global::System.String m__playerName = "original";
    public readonly global::ObFramework.Core.BindableProperty<System.Single> Volume = new();
    [RelayCommand] private System.Threading.Tasks.Task SubmitAsync(System.Threading.CancellationToken token) => Save(token);
    """);
Check(shared.Success && shared.Diagnostics.Any(d => d.Code == "OBFD204") &&
    shared.Diagnostics.Count(d => d.Code == "OBFD203") >= 2, "Partial CDE members and writable bindables must be reused.");
Check(!shared.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content.Contains("ObservableProperty"),
    "Reusing an external partial should not duplicate its data.");
Check(WithPartial("public string Other, PlayerName;").Diagnostics.Any(d => d.Code == "OBFD203"), "Multi-variable fields.");
Check(WithPartial("public string PlayerName { get; set; } = string.Empty;").Success, "Writable manual property.");
Check(WithPartial("public IBindableProperty<string> PlayerName { get; }").Success, "Read-only handle, writable value.");
Check(WithPartial("public sealed class SubmitCommand : AUICommand { public SubmitCommand(PlayerView v) : base(v, \"Submit\") {} }").Success,
    "Nested UI command with a View constructor.");
foreach (var invalid in new[]
{
    "public string PlayerName { get; private set; }",
    "public string PlayerName { private get; set; }",
    "public string PlayerName { get; init; }",
    "public string PlayerName => \"read-only\";",
    "public int Another, PlayerName;",
    "public static string PlayerName;",
    "public readonly string PlayerName;",
    "private string _playerName;",
    "public IReadonlyBindableProperty<string> PlayerName { get; }",
    "public BindableProperty<int> PlayerName { get; }",
    "[ObservableProperty] private int m_playerName;",
    "[Other.ObservableProperty] private string _playerName;",
    "#if UNITY_EDITOR\npublic string PlayerName;\n#endif",
    "[RelayCommand] private void Submit(string value) {}",
    "private void Submit() {}",
    "public int SubmitCommand;",
    "public sealed class SubmitCommand : AUICommand { public SubmitCommand(int value) {} }",
    "public sealed class SubmitCommand {}",
    "public void OnSubmit() {}"
})
{
    var rejected = WithPartial(invalid);
    Check(!rejected.Success && rejected.Files.Count == 0, "Must reject " + invalid);
}
var changed = GodotDesignerMetadataCodec.Clone(config);
changed.Bindings[2].MemberName = "Sound";
var renamed = GodotDesignerCodeGenerator.Generate(changed, "res://UI/Player/PlayerWindow.tscn", existing);
Check(!renamed.Success && renamed.Files.Count == 0 && renamed.Diagnostics.Any(d => d.Code == "OBFD209" && d.Target == "VBox/VolumeSlider"),
    "Changing an existing field to an unknown target is a rename risk.");
changed.Bindings[2].MemberName = "Volume";
changed.Bindings[2].DataType = "double";
var retyped = GodotDesignerCodeGenerator.Generate(changed, "res://UI/Player/PlayerWindow.tscn", existing);
Check(!retyped.Success && retyped.Files.Count == 0 && retyped.Diagnostics.Any(d => d.Target == "VBox/VolumeSlider"),
    "Never change an existing generated type.");
existing.WindowGeneratedSource = windowGen.Content.Replace("partial void OnWindowReady();", "partial void OnWindowReady(); public int Custom;");
Check(!GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn", existing).Success, "Protect edited window output.");
existing.WindowGeneratedSource = windowGen.Content;
existing.ViewGeneratedSource = viewGen.Content + "// custom\n";
Check(!GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn", existing).Success, "Protect edited View output.");
existing.ViewGeneratedSource = viewGen.Content;

var readOnly = GodotDesignerMetadataCodec.Clone(config);
readOnly.Bindings.RemoveAt(0);
var readOnlySource = new GodotDesignerExistingSources
{
    ViewManualSource = "namespace Game.UI { public partial class PlayerView { public IReadonlyBindableProperty<string> PlayerName { get; } } }"
};
var reader = GodotDesignerCodeGenerator.Generate(readOnly, "res://Summary.tscn", readOnlySource);
Check(reader.Success && reader.Diagnostics.Any(d => d.Code == "OBFD203"), "One-way binding to a read-only value.");
var takeover = new GodotDesignerExistingSources
{
    ViewManualSource = viewManual.Content,
    ViewGeneratedSource = viewGen.Content,
    AdditionalSources = new[] { "namespace Game.UI { public partial class PlayerView { [RelayCommand] private void Submit() { } } }" }
};
Check(!GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn", takeover).Success,
    "Replacing a generated command cannot orphan the existing partial hook.");
var otherNamespace = new GodotDesignerExistingSources
{
    AdditionalSources = new[] { "namespace Other { public partial class PlayerView { public int PlayerName; } }" }
};
var unrelated = GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn", otherNamespace);
Check(unrelated.Success && unrelated.Diagnostics.All(d => d.Code != "OBFD203"), "Do not bind an unrelated namesake.");

// Generate with the actual Unity Prefab request, reuse its declarations in Godot, and reverse direction.
var prefab = new EditorGenerationRequest
{
    ViewName = "PlayerView", WindowName = "PrefabWindow", Namespace = "Game.UI", EmitLifecycleHooks = false,
    PrefabPath = "Assets/Player.prefab", OutputDirectory = "Assets/Shared", ArchitectureTypeFullName = "Game.GameArchitecture",
    Rows = new List<BindingTableRow>
    {
        new() { ComponentName = "NameInput", Kind = UIComponentKind.InputField, ViewMemberName = "PlayerName" },
        new() { ComponentName = "SubmitButton", Kind = UIComponentKind.Button, ViewMemberName = "SubmitCommand" },
    }
};
var prefabFiles = EditorTemplateGenerator.Generate(prefab);
Check(prefabFiles.Success, "Generate Unity View and Window.");
var unityView = prefabFiles.Files.Single(f => f.Kind == GeneratedFileKind.View).Content;
var godotFromUnity = GodotDesignerCodeGenerator.Generate(config, "res://Player.tscn",
    new GodotDesignerExistingSources { ViewManualSource = unityView });
Check(godotFromUnity.Success && godotFromUnity.Diagnostics.Any(d => d.Code == "OBFD203") &&
    godotFromUnity.Diagnostics.Any(d => d.Code == "OBFD204"), "Godot reuses Unity-generated state and command.");
prefab.ExistingViewSource = viewManual.Content;
prefab.AdditionalViewSources = new[] { viewGen.Content };
var unityFromGodot = EditorTemplateGenerator.Generate(prefab);
Check(unityFromGodot.Success && !unityFromGodot.Files.Single(f => f.Kind == GeneratedFileKind.View).IsModified,
    "Unity must reuse the actual Godot partial and preserve its method.");
prefab.Rows[0].Kind = UIComponentKind.Toggle;
var unityConflict = EditorTemplateGenerator.Generate(prefab);
Check(!unityConflict.Success && unityConflict.Files.Count == 0, "Unity must reject incompatible shared members.");

// Exercise real disk I/O including an error after the first file has been replaced.
var project = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "obf-shared-view-" + Guid.NewGuid().ToString("N")));
try
{
    var root = project.FullName;
    var scripts = Directory.CreateDirectory(Path.Combine(root, config.ScriptDirectory)).FullName;
    var business = Path.Combine(root, "Business.cs");
    var scene = Path.Combine(root, "Player.tscn");
    File.WriteAllText(business, "namespace Game.UI { public partial class PlayerView { [ObservableProperty] private string _playerName; } }");
    File.WriteAllText(scene, GodotDesignerMetadataCodec.Serialize(config));
    var asset = File.ReadAllBytes(scene);
    var diskView = Path.Combine(scripts, "PlayerView.cs");
    var diskGen = Path.Combine(scripts, "PlayerView.g.cs");
    var diskWindow = Path.Combine(scripts, "PlayerWindow.g.cs");
    GodotDesignerGenerationResult Run(GodotDesignerConfig input) =>
        GodotDesignerWorkspace.Run(root, input, "res://Player.tscn", null, write: true);
    var created = Run(config);
    Check(created.Success && created.Diagnostics.Any(d => d.Code == "OBFD203"), "Discover partial in another directory.");
    var edited = File.ReadAllText(diskView).Replace("OnSubmit() { }", "OnSubmit() { PlayerName = \"saved\"; }");
    Check(edited.Contains("saved"), "Generate an editable hook on first creation.");
    File.WriteAllText(diskView, edited);
    var rerun = Run(config);
    Check(rerun.Success && rerun.Files.All(f => !f.IsModified), "No write after editing the method implementation.");
    var incoming = new[]
    {
        new GodotDesignerSceneNodeInfo("VBox/PlayerNameInput", "LineEdit"),
        new GodotDesignerSceneNodeInfo("Detail/VolumeLabel", "Label"),
        new GodotDesignerSceneNodeInfo("Other/VolumeLabel", "Label"),
        new GodotDesignerSceneNodeInfo("Detail/Inventory", "AUIComponent"),
        new GodotDesignerSceneNodeInfo("Detail/BtnSubmit", "Button"),
    };
    var draft = GodotDesignerBatch.Preview(config, incoming, rerun.Members);
    Check(draft.Bindings.Count == 8 && draft.Bindings[0].MemberName == "PlayerName" &&
        draft.Bindings[4].MemberName == "Volume" && draft.Bindings[4].DataType == "float" &&
        draft.Bindings[6].Kind == GodotDesignerBindingKind.Component &&
        draft.Bindings.Count(b => GodotDesignerBatch.ReferenceKey(b) == "SubmitCommand") == 2,
        "Keep explicit mappings and infer data, events and child references from the selection.");
    Check(Run(draft).Diagnostics.Any(d => d.Code == "OBFD108" && d.Target == "Other/VolumeLabel") &&
        Run(config).Files.All(f => !f.IsModified), "Ambiguous fields block all writes.");
    draft.Bindings.RemoveAt(5);
    draft.Bindings[4].FieldName = "_detailVolume";
    Check(GodotDesignerMetadataCodec.Serialize(config) == json1, "Discarding an edited draft leaves the original intact.");
    draft.IsComponent = true;
    draft.WindowName = "PlayerPanel";
    Check(GodotDesignerMetadataCodec.TryDeserialize(GodotDesignerMetadataCodec.Serialize(draft), out var reopened, out _)
        && reopened.IsComponent && Run(reopened).Success, "Apply component metadata and generate.");
    var repeat = Run(reopened);
    Check(repeat.Success && repeat.Files.All(f => !f.IsModified), "Regenerate a component containing a child reference.");
    const string hand = @"namespace Game.UI { public partial class PlayerPanel : AUIComponent {
        [UIBindData(nameof(PlayerView.Volume), Mode = UIBindMode.TwoWay)]
        [UIBindData(nameof(PlayerView.PlayerName), Target = ""Text"")] private LineEdit _manual;
    } }";
    var writerCollision = GodotDesignerCodeGenerator.Generate(draft, "res://Panel.tscn",
        new GodotDesignerExistingSources { WindowManualSource = hand });
    Check(!writerCollision.Success && writerCollision.Diagnostics.Any(d => d.Code == "OBFD120" && d.Target == "VBox/VolumeSlider"),
        "Detect a manual writer even when the same field also has a different data target.");
    var oldOutput = File.ReadAllText(diskGen);
    var oldWindow = File.ReadAllText(diskWindow);
    Check(!Run(changed).Success && File.ReadAllText(diskWindow) == oldWindow, "Preflight failure protects the window.");
    File.Delete(diskWindow);
    Directory.CreateDirectory(diskWindow);
    var extra = GodotDesignerMetadataCodec.Clone(config);
    extra.Bindings.Add(GodotDesignerControlCatalog.CreateDefaultEntry("Caption", "Caption", "Label"));
    Check(!Run(extra).Success && File.ReadAllText(diskGen) == oldOutput, "Rollback on write failure.");
    Check(File.ReadAllBytes(scene).SequenceEqual(asset) && File.ReadAllText(diskView) == edited, "Preserve asset and business method.");
}
finally
{
    project.Delete(recursive: true);
}

// --- Godot Designer Bridge (CLI shared contract) smoke checks ---
{
    var bridgeProject = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "obf-bridge-" + Guid.NewGuid().ToString("N")));
    try
    {
        var port = new SmokeScenePort(bridgeProject.FullName, "res://UI/Bag/BagWindow.tscn", "BagWindow",
            new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal)
            {
                ["VBox/TitleLabel"] = new("VBox/TitleLabel", "Label"),
                ["VBox/NameInput"] = new("VBox/NameInput", "LineEdit"),
                ["VBox/SaveButton"] = new("VBox/SaveButton", "Button"),
            });

        // Validate/generate before metadata exists must fail cleanly.
        var missingMeta = GodotDesignerBridge.Handle("validate", "{}", port);
        Check(!missingMeta.Ok && missingMeta.ErrorCode == "missing_metadata", "Validate without metadata must fail.");
        var missingGen = GodotDesignerBridge.Handle("generate", "{}", port);
        Check(!missingGen.Ok && missingGen.ErrorCode == "missing_metadata", "Generate without metadata must fail.");

        // Inspect seeds defaults without writing metadata.
        var insp1 = GodotDesignerBridge.Handle("inspect", "{}", port);
        Check(insp1.Ok && port.RawMetadata == null, "Inspect must succeed without writing metadata.");
        using var inspDoc1 = System.Text.Json.JsonDocument.Parse(insp1.PayloadJson);
        Check(!inspDoc1.RootElement.GetProperty("hasMetadata").GetBoolean()
            && inspDoc1.RootElement.GetProperty("configHash").GetString() == ""
            && inspDoc1.RootElement.GetProperty("nodes").GetArrayLength() == 3, "Inspect payload mismatch.");

        // Invalid bind must fail and leave metadata untouched.
        var badBind = GodotDesignerBridge.Handle("bind",
            """{"expectedConfigHash":"","operations":[{"op":"add","nodePath":"VBox/TitleLabel","memberName":"Title","mode":"TwoWay"}]}""",
            port);
        Check(!badBind.Ok && badBind.ErrorCode == "validation_failed" && port.RawMetadata == null,
            "Invalid Label TwoWay bind must leave original metadata untouched.");

        // Valid dry-run validates and computes hash without persisting.
        var dryBind = GodotDesignerBridge.Handle("bind",
            """{"expectedConfigHash":"","dryRun":true,"context":{"namespace":"Game.UI","viewName":"BagView","windowName":"BagWindow","scriptDirectory":"UI/Bag","architectureType":"Game.App"},"operations":[{"op":"batch"}]}""",
            port);
        Check(dryBind.Ok && port.RawMetadata == null, "Dry-run bind must not persist metadata.");

        // Apply real batch bind.
        var bind1 = GodotDesignerBridge.Handle("bind",
            """{"expectedConfigHash":"","context":{"namespace":"Game.UI","viewName":"BagView","windowName":"BagWindow","scriptDirectory":"UI/Bag","architectureType":"Game.App"},"operations":[{"op":"batch"}]}""",
            port);
        Check(bind1.Ok && port.RawMetadata != null && port.SaveCount == 1, "Batch bind should persist metadata.");
        using var bindDoc1 = System.Text.Json.JsonDocument.Parse(bind1.PayloadJson);
        var hash1 = bindDoc1.RootElement.GetProperty("configHash").GetString()!;
        using var dryDoc = System.Text.Json.JsonDocument.Parse(dryBind.PayloadJson);
        Check(hash1.Length == 64 && dryDoc.RootElement.GetProperty("configHash").GetString() == hash1,
            "Dry-run and applied batch must produce the same config hash.");

        // Stale expectedConfigHash must fail with conflict and keep previous metadata.
        var savedBefore = port.RawMetadata;
        var stale = GodotDesignerBridge.Handle("bind",
            """{"expectedConfigHash":"","operations":[{"op":"remove","nodePath":"VBox/TitleLabel"}]}""", port);
        Check(!stale.Ok && stale.ErrorCode == "conflict" && port.RawMetadata == savedBefore && port.SaveCount == 1,
            "Stale hash must reject bind without modifying metadata.");

        foreach (var invalidField in new[] { "\"kind\":999", "\"mode\":\"999\"" })
        {
            var invalidEnum = GodotDesignerBridge.Handle("bind",
                $$"""{"operations":[{"op":"set","nodePath":"VBox/TitleLabel",{{invalidField}}}]}""", port);
            Check(!invalidEnum.Ok && port.RawMetadata == savedBefore && port.SaveCount == 1,
                "Unknown binding kinds and modes must be rejected before saving.");
        }

        // Save failure must propagate io_error.
        port.FailNextSave = true;
        var saveFail = GodotDesignerBridge.Handle("bind",
            $$"""{"expectedConfigHash":"{{hash1}}","operations":[{"op":"set","nodePath":"VBox/TitleLabel","format":"Title: {0}"}]}""",
            port);
        Check(!saveFail.Ok && saveFail.ErrorCode == "io_error" && port.RawMetadata == savedBefore,
            "Save failure must report io_error and preserve metadata.");

        // Update entry via set.
        var bind2 = GodotDesignerBridge.Handle("bind",
            $$"""{"expectedConfigHash":"{{hash1}}","operations":[{"op":"set","nodePath":"VBox/TitleLabel","format":"Title: {0}"}]}""",
            port);
        Check(bind2.Ok, "Set bind should succeed.");
        using var bindDoc2 = System.Text.Json.JsonDocument.Parse(bind2.PayloadJson);
        var hash2 = bindDoc2.RootElement.GetProperty("configHash").GetString()!;
        var inspected = GodotDesignerBridge.Handle("inspect", "{}", port);
        Check(inspected.Ok && hash2 != hash1, "Edited config must be readable with a new hash.");
        using var afterEdit = System.Text.Json.JsonDocument.Parse(inspected.PayloadJson);
        var title = afterEdit.RootElement.GetProperty("config").GetProperty("bindings").EnumerateArray()
            .Single(binding => binding.GetProperty("nodePath").GetString() == "VBox/TitleLabel");
        Check(afterEdit.RootElement.GetProperty("configHash").GetString() == hash2
            && title.GetProperty("format").GetString() == "Title: {0}", "Inspect must return the persisted format and hash.");

        // Generate + idempotent regenerate + validate.
        var gen = GodotDesignerBridge.Handle("generate", $$"""{"expectedConfigHash":"{{hash2}}"}""", port);
        Check(gen.Ok && port.GenerateNotifyCount == 1, "Generate must write files and notify.");
        using var genDoc = System.Text.Json.JsonDocument.Parse(gen.PayloadJson);
        Check(genDoc.RootElement.GetProperty("writtenCount").GetInt32() == 4, "First generate writes 4 files.");
        var regen = GodotDesignerBridge.Handle("generate", "{}", port);
        using var regenDoc = System.Text.Json.JsonDocument.Parse(regen.PayloadJson);
        Check(regen.Ok && regenDoc.RootElement.GetProperty("writtenCount").GetInt32() == 0, "Regenerate must be idempotent.");

        // Delete a node in the live scene -> validate & generate must fail without touching files.
        var windowGenPath = Path.Combine(bridgeProject.FullName, "UI", "Bag", "BagWindow.g.cs");
        var windowGenBefore = File.ReadAllText(windowGenPath);
        port.Nodes.Remove("VBox/TitleLabel");
        var valBroken = GodotDesignerBridge.Handle("validate", "{}", port);
        Check(!valBroken.Ok && valBroken.ErrorCode == "validation_failed", "Missing node must fail validate.");
        var genBroken = GodotDesignerBridge.Handle("generate", "{}", port);
        Check(!genBroken.Ok && genBroken.ErrorCode == "validation_failed" && File.ReadAllText(windowGenPath) == windowGenBefore,
            "Failed generate must keep existing generated file intact.");
        var removeMissing = GodotDesignerBridge.Handle("bind",
            $$"""{"expectedConfigHash":"{{hash2}}","operations":[{"op":"remove","nodePath":"VBox/TitleLabel"}]}""", port);
        Check(removeMissing.Ok, "Removing broken binding must succeed.");
        var valFixed = GodotDesignerBridge.Handle("validate", "{}", port);
        Check(valFixed.Ok, "Validate after removing broken binding must pass.");
    }
    finally
    {
        bridgeProject.Delete(recursive: true);
    }
}

DesignerShopSmoke.Run();
DesignerCommandSmoke.Run();
Console.WriteLine("Editor.Core + Godot Designer smoke checks passed.");

internal sealed class SmokeScenePort : IGodotUiScenePort
{
    public SmokeScenePort(string root, string scenePath, string windowName, Dictionary<string, GodotDesignerSceneNodeInfo> nodes, string? rawMetadata = null)
    {
        RawMetadata = rawMetadata;
        ProjectRoot = root;
        ScenePath = scenePath;
        WindowName = windowName;
        Nodes = nodes;
    }

    public string ProjectRoot { get; }
    public string ScenePath { get; }
    public string WindowName { get; }
    public Dictionary<string, GodotDesignerSceneNodeInfo> Nodes { get; }
    public string? RawMetadata { get; private set; }
    public int SaveCount { get; private set; }
    public int GenerateNotifyCount { get; private set; }
    public bool FailNextSave { get; set; }

    public bool TryResolveTarget(string? scenePath, string? windowPath, bool allowOpen,
        out GodotUiTarget? target, out string errorCode, out string message)
    {
        target = new GodotUiTarget(ScenePath, ".", WindowName, RawMetadata, Nodes,
            cfg => cfg.Bindings.Select(b => b.NodePath).Distinct(StringComparer.Ordinal)
                .Where(Nodes.ContainsKey).ToDictionary(p => p, p => Nodes[p], StringComparer.Ordinal));
        errorCode = string.Empty;
        message = string.Empty;
        return true;
    }

    public bool TrySaveMetadata(GodotUiTarget target, string json, bool saveScene,
        out string errorCode, out string message)
    {
        if (FailNextSave)
        {
            FailNextSave = false;
            errorCode = "io_error";
            message = "Simulated save failure.";
            return false;
        }
        RawMetadata = json;
        if (saveScene) SaveCount++;
        errorCode = string.Empty;
        message = string.Empty;
        return true;
    }

    public void NotifyGenerated(GodotUiTarget target, bool anyModified)
    {
        if (anyModified) GenerateNotifyCount++;
    }
}
