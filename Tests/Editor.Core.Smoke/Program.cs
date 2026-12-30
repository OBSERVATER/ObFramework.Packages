using System;
using System.Collections.Generic;
using System.Linq;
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

Console.WriteLine("Editor.Core + Godot Designer smoke checks passed.");
