using System;
using ObFramework.Editor.Core;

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
Console.WriteLine("Editor.Core smoke checks passed.");
