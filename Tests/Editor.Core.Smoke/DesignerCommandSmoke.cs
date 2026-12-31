using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ObFramework.GodotEditor.Designer;

internal static class DesignerCommandSmoke
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        const string mapText = "Game.Rarity.Rare = enum(Game.Color.Gold)\nGame.Rarity.Common = typeof(int)";
        var map = GodotDesignerMapTextCodec.Parse(mapText, out var error);
        Check(error == null && map?.Count == 2 && map[0].Value.Kind == GodotDesignerConstantKind.Enum &&
            map[0].Value.EnumType == "Game.Color" && map[1].Value.Kind == GodotDesignerConstantKind.Type &&
            GodotDesignerMapTextCodec.Format(map) == mapText, "Typed Map values must survive Dock editing.");
        Check(GodotDesignerMapTextCodec.Parse("Game.Rarity.Rare = enum(Gold)", out error) == null && error != null,
            "Malformed enum values must report an error.");

        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "obf-command-" + Guid.NewGuid().ToString("N")));
        try
        {
            var button = new GodotDesignerBindingEntry
            {
                NodePath = "Buy", ControlType = "Button", FieldName = "_buy",
                Kind = GodotDesignerBindingKind.Command, MemberName = "BuyCommand",
            };
            var input = new GodotDesignerBindingEntry
            {
                NodePath = "Input", ControlType = "LineEdit", FieldName = "_input",
                Kind = GodotDesignerBindingKind.Command, MemberName = "Buy", CommandParameterType = "int",
            };
            var config = new GodotDesignerConfig
            {
                Namespace = "Game.UI", ViewName = "CartView", WindowName = "CartWindow",
                ContractName = "ICartContract", ArchitectureType = "Game.CartArch", Level = "Common",
                ScriptDirectory = "UI/Cart", Bindings = new List<GodotDesignerBindingEntry> { button, input },
            };
            GodotDesignerGenerationResult Generate(bool write = false) =>
                GodotDesignerWorkspace.Run(root.FullName, config, "res://UI/Cart/CartWindow.tscn", null, write);
            void CheckConflict()
            {
                var result = Generate();
                Check(!result.Success && result.Diagnostics.Any(d => d.Code == "OBFD214" && d.BindingIndex == 1 &&
                    d.NodePath == config.Bindings[1].NodePath), "Incompatible command declarations must pinpoint the second row.");
            }
            CheckConflict();
            config.Bindings.Reverse();
            CheckConflict();
            input.CommandParameterType = null;
            input.CanExecute = "CanChange";
            CheckConflict();

            input.CommandParameterType = "int";
            input.MemberName = "ChangeCountCommand";
            button.NodePath = "Toggle";
            button.ControlType = "CheckBox";
            button.CommandParameterType = "bool";
            button.CanExecute = "CanChange";
            button.CanExecuteDependsOn = new List<string> { "Count" };
            config.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "Total", ControlType = "Label", FieldName = "_total",
                Kind = GodotDesignerBindingKind.Data, MemberName = "Count", DataType = "int",
            });
            var first = Generate(true);
            Check(first.Success, string.Join("; ", first.Diagnostics));
            Check(first.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewManual).Content.Contains("bool CanChange()"),
                "Commands with different parameters must share a parameterless predicate.");
            const string dependency = "NotifyCanExecuteChangedForAttribute(nameof(BuyCommand))";
            Check(first.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content.Contains(dependency),
                "First generation must include the dependency.");
            button.CanExecuteDependsOn = null;
            button.CanExecute = null;
            var next = Generate(true);
            Check(next.Success, string.Join("; ", next.Diagnostics));
            var source = next.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content;
            Check(!source.Contains(dependency) && source.Split("CanExecute = nameof(CanChange)").Length == 2,
                "Clearing a command policy must preserve other commands and remove stale dependencies.");
            var repeat = Generate();
            Check(repeat.Success && repeat.Files.All(f => !f.IsModified), "Command regeneration must stabilize.");

            input.CanExecuteDependsOn = new List<string> { "Count" };
            Check(Generate(true).Success, "Adding a new dependency must succeed.");
            config.WindowName = "OtherCartWindow";
            input.CanExecute = null;
            input.CanExecuteDependsOn = null;
            var other = Generate(true);
            Check(other.Success, "A second window must reuse the shared command.");
            var sharedView = other.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content;
            Check(sharedView.Contains("NotifyCanExecuteChangedForAttribute(nameof(ChangeCountCommand))") &&
                sharedView.Contains("CanExecute = nameof(CanChange)"),
                "The second window must retain the shared command's dependency and predicate.");
            var shared = Generate();
            Check(shared.Success && shared.Files.All(f => !f.IsModified),
                "Regenerating a second window must preserve shared command dependencies and predicate.");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
