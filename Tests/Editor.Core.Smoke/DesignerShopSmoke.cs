using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ObFramework.GodotEditor.Designer;

internal static class DesignerShopSmoke
{
    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }

    public static void Run()
    {
        var nodes = new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal)
        {
            ["GoldLabel"] = new("GoldLabel", "Label"),
            ["ItemNameLabel"] = new("ItemNameLabel", "Label"),
            ["RarityLabel"] = new("RarityLabel", "Label"),
            ["StockLabel"] = new("StockLabel", "Label"),
            ["DiscountCheck"] = new("DiscountCheck", "CheckBox"),
            ["PriceInput"] = new("PriceInput", "LineEdit"),
            ["BuyButton"] = new("BuyButton", "Button"),
            ["ProgressBar"] = new("ProgressBar", "ProgressBar"),
            ["BadgeRect"] = new("BadgeRect", "ColorRect"),
        };

        var shopConfig = new GodotDesignerConfig
        {
            Namespace = "Game.UI",
            ViewName = "ShopView",
            WindowName = "ShopWindow",
            ContractName = "IShopContract",
            ArchitectureType = "Game.ShopArch",
            Level = "Common",
            ScriptDirectory = "UI/Shop",
            Bindings = new List<GodotDesignerBindingEntry>
            {
                // Existing BindableProperty<int>
                new()
                {
                    NodePath = "GoldLabel", ControlType = "Label", FieldName = "_goldLabel",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "Gold", DataType = "int",
                    Mode = GodotDesignerBindMode.OneWay, Format = "金币: {0}",
                },
                // Multi-target on ItemNameLabel: default Text + explicit Visible + explicit Modulate (local converter)
                new()
                {
                    NodePath = "ItemNameLabel", ControlType = "Label", FieldName = "_itemNameLabel",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "ItemName", DataType = "string",
                },
                new()
                {
                    NodePath = "ItemNameLabel", ControlType = "Label", FieldName = "_itemNameLabel",
                    Kind = GodotDesignerBindingKind.Data, Target = "Visible", MemberName = "HasSelection", DataType = "bool",
                },
                new()
                {
                    NodePath = "ItemNameLabel", ControlType = "Label", FieldName = "_itemNameLabel",
                    Kind = GodotDesignerBindingKind.Data, Target = "Modulate", MemberName = "Rarity", DataType = "Game.UI.ItemRarity",
                    Converter = "RarityColor",
                },
                // Enum map with public static converter check on TooltipText
                new()
                {
                    NodePath = "RarityLabel", ControlType = "Label", FieldName = "_rarityLabel",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "Rarity", DataType = "Game.UI.ItemRarity",
                    Map = new List<GodotDesignerMapEntry>
                    {
                        new() { Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = "Game.UI.ItemRarity", Value = "Common" }, Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "普通" } },
                        new() { Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = "Game.UI.ItemRarity", Value = "Rare" }, Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "稀有" } },
                    },
                    DefaultValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "未知" },
                },
                new()
                {
                    NodePath = "RarityLabel", ControlType = "Label", FieldName = "_rarityLabel",
                    Kind = GodotDesignerBindingKind.Data, Target = "TooltipText", MemberName = "Price", DataType = "int",
                    Converter = "FormatPriceTooltip", ConverterType = "Game.UI.ShopConverters",
                },
                // Plain unobservable property (must warn OBFD213)
                new()
                {
                    NodePath = "StockLabel", ControlType = "Label", FieldName = "_stockLabel",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "PlainStock", DataType = "int",
                    Format = "库存: {0}",
                },
                // Bool Invert TwoWay
                new()
                {
                    NodePath = "DiscountCheck", ControlType = "CheckBox", FieldName = "_discountCheck",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "IsSoldOut", DataType = "bool",
                    Mode = GodotDesignerBindMode.TwoWay, Invert = true,
                },
                // Price input TwoWay with local ConvertBack
                new()
                {
                    NodePath = "PriceInput", ControlType = "LineEdit", FieldName = "_priceInput",
                    Kind = GodotDesignerBindingKind.Data, MemberName = "Price", DataType = "int",
                    Mode = GodotDesignerBindMode.TwoWay, Converter = "FormatPrice", ConvertBack = "TryParsePrice",
                },
                // Button multi-target: Command (CanExecute + DependsOn) + Text + TooltipText
                new()
                {
                    NodePath = "BuyButton", ControlType = "Button", FieldName = "_buyButton",
                    Kind = GodotDesignerBindingKind.Command, MemberName = "BuyCommand",
                    CanExecute = "CanBuy", CanExecuteDependsOn = new List<string> { "Price", "Gold" },
                },
                new()
                {
                    NodePath = "BuyButton", ControlType = "Button", FieldName = "_buyButton",
                    Kind = GodotDesignerBindingKind.Data, Target = "Text", MemberName = "CanAfford", DataType = "bool",
                    TrueValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "购买" },
                    FalseValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "金币不足" },
                },
                // Explicit target on generic Godot control (ColorRect)
                new()
                {
                    NodePath = "BadgeRect", ControlType = "ColorRect", FieldName = "_badgeRect",
                    Kind = GodotDesignerBindingKind.Data, Target = "Visible", MemberName = "HasSelection", DataType = "bool",
                },
            },
        };

        // 1. Metadata round-trip preserves all #18 fields deterministically.
        var json1 = GodotDesignerMetadataCodec.Serialize(shopConfig);
        var json2 = GodotDesignerMetadataCodec.Serialize(shopConfig);
        Check(json1 == json2, "Shop metadata serialization must be deterministic.");
        Check(!json1.Contains("hasExplicitTarget") && !json1.Contains("clrTypeName"),
            "Computed helper properties must not bloat serialized metadata.");
        Check(GodotDesignerMetadataCodec.TryDeserialize(json1, out var decoded, out var err), $"Shop metadata decode failed: {err}");
        Check(decoded.Bindings.Count == shopConfig.Bindings.Count
            && decoded.Bindings[4].Map?.Count == 2
            && decoded.Bindings[5].ConverterType == "Game.UI.ShopConverters"
            && decoded.Bindings[9].CanExecute == "CanBuy"
            && decoded.Bindings[9].CanExecuteDependsOn?.Count == 2,
            "Round-tripped shop metadata lost #18 fields.");

        // Codec edge cases
        Check(!GodotDesignerMetadataCodec.TryDeserialize("null", out _, out _), "null JSON must fail.");
        Check(!GodotDesignerMetadataCodec.TryDeserialize("[]", out _, out _), "array JSON must fail.");
        Check(!GodotDesignerMetadataCodec.TryDeserialize("{\"version\":1,\"bindings\":[null]}", out _, out _), "null binding entry must fail.");
        Check(!GodotDesignerMetadataCodec.TryDeserialize("{\"version\":1,\"bindings\":[{\"nodePath\":\"A\",\"map\":[{\"value\":null}]}]}", out _, out _), "Map null value must fail.");
        Check(!GodotDesignerMetadataCodec.TryDeserialize("{\"version\":1,\"bindings\":[{\"nodePath\":\"A\",\"canExecuteDependsOn\":[null]}]}", out _, out _), "CanExecuteDependsOn null entry must fail.");
        Check(GodotDesignerMetadataCodec.TryDeserialize("{\"version\":1,\"bindings\":[{\"nodePath\":\"A\",\"canExecuteDependsOn\":[\" Gold \",\"Gold\",\" \"]}]}", out var dedupCfg, out _)
            && dedupCfg.Bindings[0].CanExecuteDependsOn?.Count == 1 && dedupCfg.Bindings[0].CanExecuteDependsOn![0] == "Gold",
            "CanExecuteDependsOn must trim and deduplicate.");

        // MapTextCodec round-trip (char, escapes, bare decimal, bool, null, numeric suffixes)
        var mapItems = new List<GodotDesignerMapEntry>
        {
            new() { Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = "Game.UI.ItemRarity", Value = "Common" }, Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "A\nB\t\"C\"\\D" } },
            new() { Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = "Game.UI.ItemRarity", Value = "Rare" }, Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Char, Value = "X" } },
            new() { Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Null }, Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Double, Value = "1.5" } },
        };
        foreach (var overflow in new[] { "1e100f", "-1e999d", "1e999" })
            Check(GodotDesignerMapTextCodec.Parse("Game.UI.ItemRarity.Common = " + overflow, out var error) == null && error != null,
                "Overflowing floating-point literals must be rejected: " + overflow);
        var formattedMap = GodotDesignerMapTextCodec.Format(mapItems);
        var reparsedMap = GodotDesignerMapTextCodec.Parse(formattedMap, out var mapErr);
        Check(mapErr == null && reparsedMap != null && reparsedMap.Count == 3
            && reparsedMap[0].Value.Kind == GodotDesignerConstantKind.String && reparsedMap[0].Value.Value == "A\nB\t\"C\"\\D"
            && reparsedMap[1].Value.Kind == GodotDesignerConstantKind.Char && reparsedMap[1].Value.Value == "X"
            && reparsedMap[2].Value.Kind == GodotDesignerConstantKind.Double && reparsedMap[2].Value.Value == "1.5",
            $"MapTextCodec round-trip failed: err={mapErr}, text={formattedMap}");
        var bareDec = GodotDesignerMapTextCodec.Parse("Game.UI.ItemRarity.Common = 2.5\nGame.UI.ItemRarity.Rare = true\nnull = null", out var bareErr);
        Check(bareErr == null && bareDec != null && bareDec[0].Value.Kind == GodotDesignerConstantKind.Double && bareDec[1].Value.Kind == GodotDesignerConstantKind.Bool && bareDec[2].Value.Kind == GodotDesignerConstantKind.Null,
            "MapTextCodec must parse bare decimal, bool, and null.");

        // 2. Validator negative cases with pinpoint BindingIndex & NodePath.
        var badNested = GodotDesignerMetadataCodec.Clone(shopConfig);
        badNested.Bindings.Add(new GodotDesignerBindingEntry
        {
            NodePath = "ProgressBar", ControlType = "ProgressBar", FieldName = "_progressBar",
            Kind = GodotDesignerBindingKind.Data, Target = "Value", MemberName = "SelectedItem..Price", DataType = "int",
        });
        var badNestedDiag = GodotDesignerValidator.Validate(badNested, nodes).FirstOrDefault(d => d.Code == "OBFD128");
        Check(badNestedDiag != null && badNestedDiag.NodePath == "ProgressBar" && badNestedDiag.BindingIndex == shopConfig.Bindings.Count,
            "Invalid nested path syntax must report OBFD128 with exact nodePath and bindingIndex.");

        var dupTarget = GodotDesignerMetadataCodec.Clone(shopConfig);
        dupTarget.Bindings.Add(new GodotDesignerBindingEntry
        {
            NodePath = "ItemNameLabel", ControlType = "Label", FieldName = "_itemNameLabel",
            Kind = GodotDesignerBindingKind.Data, Target = "Visible", MemberName = "IsSoldOut", DataType = "bool",
        });
        var dupDiag = GodotDesignerValidator.Validate(dupTarget, nodes).FirstOrDefault(d => d.Code == "OBFD103");
        Check(dupDiag != null && dupDiag.BindingIndex == shopConfig.Bindings.Count, "Duplicate explicit target must pinpoint the new row.");

        var fieldMismatch = GodotDesignerMetadataCodec.Clone(shopConfig);
        fieldMismatch.Bindings[2].FieldName = "_otherLabel";
        Check(GodotDesignerValidator.Validate(fieldMismatch, nodes).Any(d => d.Code == "OBFD108" && d.BindingIndex == 2),
            "Mismatched FieldName on same node must report OBFD108 at row index 2.");

        var btnDisabled = GodotDesignerMetadataCodec.Clone(shopConfig);
        btnDisabled.Bindings.Add(new GodotDesignerBindingEntry
        {
            NodePath = "BuyButton", ControlType = "Button", FieldName = "_buyButton",
            Kind = GodotDesignerBindingKind.Data, Target = "Disabled", MemberName = "IsSoldOut", DataType = "bool",
        });
        Check(GodotDesignerValidator.Validate(btnDisabled, nodes).Any(d => d.Code == "OBFD103" && d.NodePath == "BuyButton"),
            "Button Command + Disabled data binding must conflict.");

        var mutexTransform = GodotDesignerMetadataCodec.Clone(shopConfig);
        mutexTransform.Bindings[4].Converter = "RarityText";
        Check(GodotDesignerValidator.Validate(mutexTransform, nodes).Any(d => d.Code == "OBFD124" && d.BindingIndex == 4),
            "Map + Converter must be rejected.");

        var convertBackOneWay = GodotDesignerMetadataCodec.Clone(shopConfig);
        convertBackOneWay.Bindings[8].Mode = GodotDesignerBindMode.OneWay;
        Check(GodotDesignerValidator.Validate(convertBackOneWay, nodes).Any(d => d.Code == "OBFD125" && d.BindingIndex == 8),
            "ConvertBack on OneWay binding must be rejected.");

        var twoWayBoolMap = GodotDesignerMetadataCodec.Clone(shopConfig);
        twoWayBoolMap.Bindings[7].Invert = false;
        twoWayBoolMap.Bindings[7].TrueValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Bool, Value = "true" };
        Check(GodotDesignerValidator.Validate(twoWayBoolMap, nodes).Any(d => d.Code == "OBFD115" && d.BindingIndex == 7),
            "TwoWay with BoolMap and no ConvertBack must be rejected.");

        var btnParam = GodotDesignerMetadataCodec.Clone(shopConfig);
        btnParam.Bindings[9].CommandParameterType = "int";
        Check(GodotDesignerValidator.Validate(btnParam, nodes).Any(d => d.Code == "OBFD126" && d.BindingIndex == 9),
            "Button command parameter must be rejected.");

        var badFmt = GodotDesignerMetadataCodec.Clone(shopConfig);
        badFmt.Bindings[0].Format = "金币: {1}";
        Check(GodotDesignerValidator.Validate(badFmt, nodes).Any(d => d.Code == "OBFD117" && d.BindingIndex == 0),
            "Format referencing {1} must be rejected.");

        // Escaped literal braces in Format must pass (M8).
        var escapedFmt = GodotDesignerMetadataCodec.Clone(shopConfig);
        escapedFmt.Bindings[0].Format = "{{1}} qty:{0}";
        Check(!GodotDesignerValidator.HasErrors(GodotDesignerValidator.Validate(escapedFmt, nodes)),
            "Escaped brace literal in Format must be accepted.");

        // Explicit Target = "Text" TwoWay with unsupported bool type must fail OBFD118 (M2).
        var explicitTwoWayBad = GodotDesignerMetadataCodec.Clone(shopConfig);
        explicitTwoWayBad.Bindings[9].MemberName = "Other";
        explicitTwoWayBad.Bindings.Add(new GodotDesignerBindingEntry
        {
            NodePath = "PriceInput", ControlType = "LineEdit", FieldName = "_priceInput",
            Kind = GodotDesignerBindingKind.Data, Target = "Text", MemberName = "FlagVal",
            DataType = "bool", Mode = GodotDesignerBindMode.TwoWay, Format = "{0}",
        });
        explicitTwoWayBad.Bindings.RemoveAt(8); // avoid duplicate Text on PriceInput
        Check(GodotDesignerValidator.Validate(explicitTwoWayBad, nodes).Any(d => d.Code == "OBFD118" && d.NodePath == "PriceInput"),
            "Explicit Target=Text TwoWay bool without ConvertBack must fail OBFD118.");

        // Map duplicate enum key, null key on non-nullable enum, and BoolMap DefaultValue on non-nullable bool.
        var dupEnumKey = GodotDesignerMetadataCodec.Clone(shopConfig);
        dupEnumKey.Bindings[4].Map!.Add(new GodotDesignerMapEntry
        {
            Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = "Game.UI.ItemRarity", Value = "Rare" },
            Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "重复" },
        });
        Check(GodotDesignerValidator.Validate(dupEnumKey, nodes).Any(d => d.Code == "OBFD124" && d.BindingIndex == 4),
            "Duplicate Map enum key must fail OBFD124.");

        var nullKeyNonNullable = GodotDesignerMetadataCodec.Clone(shopConfig);
        nullKeyNonNullable.Bindings[4].Map!.Add(new GodotDesignerMapEntry
        {
            Key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Null },
            Value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "空" },
        });
        Check(GodotDesignerValidator.Validate(nullKeyNonNullable, nodes).Any(d => d.Code == "OBFD124" && d.BindingIndex == 4),
            "null key on non-nullable enum Map must fail OBFD124.");

        var nonNullBoolDefault = GodotDesignerMetadataCodec.Clone(shopConfig);
        nonNullBoolDefault.Bindings[10].DefaultValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "缺省" };
        Check(GodotDesignerValidator.Validate(nonNullBoolDefault, nodes).Any(d => d.Code == "OBFD124" && d.BindingIndex == 10),
            "DefaultValue on non-nullable bool BoolMap must fail OBFD124.");

        var nullableBoolMap = GodotDesignerMetadataCodec.Clone(shopConfig);
        nullableBoolMap.Bindings[10].DataType = "bool?";
        nullableBoolMap.Bindings[10].DefaultValue = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = "未知" };
        Check(!GodotDesignerValidator.HasErrors(GodotDesignerValidator.Validate(nullableBoolMap, nodes)),
            "Nullable bool? BoolMap with DefaultValue must pass validation.");

        // 3. Workspace generation: BindableProperty, computed ObservableProperty, plain unobservable warning,
        //    public static converter validation, multi-target field grouping, first-time stubs, manual preservation.
        var project = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "obf-shop-" + Guid.NewGuid().ToString("N")));
        try
        {
            var root = project.FullName;
            File.WriteAllText(Path.Combine(root, "ShopExtras.cs"), """
                namespace Game.UI
                {
                    public enum ItemRarity { Common, Rare }
                    public partial class ShopView
                    {
                        public global::ObFramework.Core.BindableProperty<int> Gold { get; } = new();
                        public int PlainStock { get; set; }
                        [global::ObFramework.Plugins.UI.ObservableProperty]
                        public bool CanAfford => Gold.Value >= Price;
                    }
                    public static class ShopConverters
                    {
                        public static string FormatPriceTooltip(long value) => "fallback";
                        public static string Ambiguous(long value) => "long";
                        public static string Ambiguous(double value) => "double";
                        public static int Parse(string value) => 0;
                        public static bool Parse(string value, out int result) { result = 0; return true; }
                        public static string FormatPriceTooltip(int value) => $"单价 {value} 金币";
                    }
                }
                """);

            var first = GodotDesignerWorkspace.Run(root, shopConfig, "res://UI/Shop/ShopWindow.tscn", nodes, write: true);
            Check(first.Success, "Shop workspace generation failed: " + string.Join("; ", first.Diagnostics));
            Check(first.Diagnostics.Any(d => d.Code == "OBFD213" && d.NodePath == "StockLabel" && d.BindingIndex == 6),
                "PlainStock must emit OBFD213 unobservable refresh warning.");
            Check(!first.Diagnostics.Any(d => d.Code == "OBFD213" && d.Target == "BuyButton#Text"),
                "Computed [ObservableProperty] CanAfford must NOT warn as unobservable.");
            Check(first.Diagnostics.Any(d => d.Code == "OBFD216" && d.NodePath == "BuyButton"),
                "BindableProperty Gold in CanExecuteDependsOn must warn OBFD216.");

            var viewGen = first.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content;
            var viewManual = first.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewManual).Content;
            var windowGen = first.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowGenerated).Content;
            var windowManual = first.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowManual).Content;
            Check(!viewGen.Contains("_gold"), "Existing BindableProperty Gold must not be duplicated.");
            Check(!viewGen.Contains("_plainStock"), "Existing PlainStock must not be duplicated.");
            Check(!viewGen.Contains("_canAfford"), "Existing computed CanAfford must not be duplicated.");
            Check(viewGen.Contains("NotifyCanExecuteChangedForAttribute(nameof(BuyCommand))"), "Generated Price must carry NotifyCanExecuteChangedFor.");
            Check(viewGen.Contains("CanExecute = nameof(CanBuy)"), "Buy command must emit CanExecute.");
            Check(viewManual.Contains("private bool CanBuy() => true;") && viewManual.Contains("partial void OnBuy() { }"),
                "First-time ShopView.cs must scaffold OnBuy and CanBuy.");
            Check(windowManual.Contains("RarityColor") && windowManual.Contains("TryParsePrice") && windowManual.Contains("OnBindingParseError") &&
                windowManual.Contains("global::System.Convert.ToString(value) ?? string.Empty"),
                "First-time ShopWindow.cs must scaffold C# 9 safe local converters and OnBindingParseError.");
            Check(windowGen.Split("private global::Godot.Label _itemNameLabel = null!;").Length == 2,
                "Multi-target Label must emit exactly one field.");
            Check(windowGen.Split("_itemNameLabel ??= GetNodeOrNull").Length == 2,
                "Multi-target Label must resolve once in ResolveBoundControls.");
            Check(windowGen.Contains("Map = new object[] { global::Game.UI.ItemRarity.Common, \"普通\", global::Game.UI.ItemRarity.Rare, \"稀有\" }"),
                "Enum Map must be emitted cleanly.");
            Check(windowGen.Contains("ConverterType = typeof(global::Game.UI.ShopConverters)"),
                "Public static ConverterType must be emitted cleanly.");
            Check(windowGen.Contains("Invert = true"), "Invert must be emitted.");

            // Idempotent regenerate with OBFD210 integrity check passing on new attribute syntax.
            var second = GodotDesignerWorkspace.Run(root, shopConfig, "res://UI/Shop/ShopWindow.tscn", nodes, write: true);
            Check(second.Success && second.Files.All(f => !f.IsModified),
                "Shop regeneration must be idempotent: " + string.Join("; ", second.Diagnostics));

            // Edit manual OnBuy implementation and add a second sync command + new Target on an existing field:
            // must preserve hand-written OnBuy and avoid false OBFD209 rename error.
            var shopViewPath = Path.Combine(root, "UI", "Shop", "ShopView.cs");
            var editedView = File.ReadAllText(shopViewPath).Replace("partial void OnBuy() { }", "partial void OnBuy() { Gold.Value -= Price; }");
            File.WriteAllText(shopViewPath, editedView);
            var extended = GodotDesignerMetadataCodec.Clone(shopConfig);
            extended.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "BuyButton", ControlType = "Button", FieldName = "_buyButton",
                Kind = GodotDesignerBindingKind.Data, Target = "TooltipText", MemberName = "ItemName", DataType = "string",
            });
            // Default [UIBindData] (no Target) + [UIBindCommand] on the same control must conflict (matches OBFU105).
            var defaultAndCmd = GodotDesignerMetadataCodec.Clone(extended);
            defaultAndCmd.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "PriceInput", ControlType = "LineEdit", FieldName = "_priceInput",
                Kind = GodotDesignerBindingKind.Command, MemberName = "SubmitPriceCommand", CommandParameterType = "int",
            });
            Check(GodotDesignerValidator.Validate(defaultAndCmd, nodes).Any(d => d.Code == "OBFD103" && d.NodePath == "PriceInput"),
                "Default [UIBindData] + [UIBindCommand] on the same node must fail with OBFD103.");

            // Parameterized command on a separate LineEdit (or with explicit Target) must succeed.
            var paramNodes = new Dictionary<string, GodotDesignerSceneNodeInfo>(nodes)
            {
                ["SearchInput"] = new("SearchInput", "LineEdit"),
            };
            extended.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "SearchInput", ControlType = "LineEdit", FieldName = "_searchInput",
                Kind = GodotDesignerBindingKind.Command, MemberName = "SubmitPriceCommand", CommandParameterType = "int",
            });
            var third = GodotDesignerWorkspace.Run(root, extended, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: true);
            Check(third.Success, "Adding new target and parameterized command must succeed: " + string.Join("; ", third.Diagnostics));
            Check(File.ReadAllText(shopViewPath) == editedView, "Existing hand-written ShopView.cs must never be overwritten.");

            var ambiguous = GodotDesignerMetadataCodec.Clone(extended);
            ambiguous.Bindings[5].Converter = "Ambiguous";
            ambiguous.Bindings[8].ConverterType = "Game.UI.ShopConverters";
            ambiguous.Bindings[8].Converter = "FormatPriceTooltip";
            ambiguous.Bindings[8].ConvertBack = "Parse";
            var overloaded = GodotDesignerWorkspace.Run(root, ambiguous, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false);
            Check(!overloaded.Success && overloaded.Diagnostics.Where(d => d.Code == "OBFD215")
                .Select(d => d.BindingIndex).SequenceEqual(new[] { 5, 8 }),
                "Tied forward and reverse converter overloads must be rejected at their respective rows: " +
                string.Join("; ", overloaded.Diagnostics));

            // Missing external static converter method must report OBFD215.
            var badConv = GodotDesignerMetadataCodec.Clone(extended);
            badConv.Bindings[5].Converter = "DoesNotExist";
            Check(GodotDesignerWorkspace.Run(root, badConv, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false)
                .Diagnostics.Any(d => d.Code == "OBFD215" && d.BindingIndex == 5 && d.NodePath == "RarityLabel"),
                "Missing external static converter method must fail with OBFD215 at index 5.");

            // Missing local converter on existing Window.cs must also report OBFD215.
            var badLocalConv = GodotDesignerMetadataCodec.Clone(extended);
            badLocalConv.Bindings[3].Converter = "MissingLocalColor";
            Check(GodotDesignerWorkspace.Run(root, badLocalConv, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false)
                .Diagnostics.Any(d => d.Code == "OBFD215" && d.BindingIndex == 3 && d.NodePath == "ItemNameLabel"),
                "Missing local converter method must fail with OBFD215 at index 3.");

            // Second window reusing generated View.g.cs without specifying CanExecute must preserve CanExecute (H3).
            var secondWindowCfg = new GodotDesignerConfig
            {
                Namespace = "Game.UI", ViewName = "ShopView", WindowName = "QuickBuyWindow",
                ContractName = "IShopContract", ArchitectureType = "Game.ShopArch",
                Level = "Common", ScriptDirectory = "UI/Shop",
                Bindings = new List<GodotDesignerBindingEntry>
                {
                    new() { NodePath = "QuickBuyBtn", ControlType = "Button", FieldName = "_quickBuyBtn", Kind = GodotDesignerBindingKind.Command, MemberName = "BuyCommand" },
                },
            };
            var quickBuy = GodotDesignerWorkspace.Run(root, secondWindowCfg, "res://UI/Shop/QuickBuyWindow.tscn",
                new Dictionary<string, GodotDesignerSceneNodeInfo> { ["QuickBuyBtn"] = new("QuickBuyBtn", "Button") }, write: false);
            Check(quickBuy.Success && quickBuy.Files.Single(f => f.Role == GodotGeneratedFileRole.ViewGenerated).Content.Contains("CanExecute = nameof(CanBuy)"),
                "Second window omitting CanExecute must preserve existing generated CanExecute. Diags: " +
                string.Join("; ", quickBuy.Diagnostics) + " ViewGen: " +
                (quickBuy.Files.FirstOrDefault(f => f.Role == GodotGeneratedFileRole.ViewGenerated)?.Content ?? "<none>"));

            // Missing async command when View.cs already exists must report OBFD214 without overwriting View.cs.
            var badAsync = GodotDesignerMetadataCodec.Clone(extended);
            badAsync.Bindings[9].IsAsync = true;
            badAsync.Bindings[9].MemberName = "CheckoutCommand";
            var asyncFail = GodotDesignerWorkspace.Run(root, badAsync, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false);
            Check(!asyncFail.Success && asyncFail.Diagnostics.Any(d => d.Code == "OBFD214") && File.ReadAllText(shopViewPath) == editedView,
                "New async command with existing View.cs must report OBFD214 without touching View.cs.");

            // Nested path validation & emission against real project types (including unobservable segment OBFD213,
            // namespace-nested type H4, TwoWay struct segment M3, and single OBFD213 summary M1).
            File.WriteAllText(Path.Combine(root, "ShopModels.cs"), """
                namespace Game.UI
                {
                    public struct ShopStructBox { public int Amount { get; set; } }
                    public sealed class ShopItemInfo
                    {
                        public sealed class StatsInfo
                        {
                            public string Label { get; set; } = "";
                        }
                        public string Name { get; set; } = "";
                        public StatsInfo Stats { get; set; } = new();
                        public global::ObFramework.Core.BindableProperty<int> DetailPrice { get; } = new();
                    }
                }
                """);
            File.WriteAllText(Path.Combine(root, "Selection.cs"), """
                namespace Game.UI
                {
                    public partial class ShopView
                    {
                        public ShopItemInfo? SelectedItem { get; set; }
                        public ShopStructBox Box { get; set; }
                        public UnknownExternalItem? ExternalItem { get; set; }
                    }
                }
                """);
            var withNested = GodotDesignerMetadataCodec.Clone(extended);
            withNested.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "ProgressBar", ControlType = "ProgressBar", FieldName = "_progressBar",
                Kind = GodotDesignerBindingKind.Data, Target = "Value", MemberName = "SelectedItem.DetailPrice", DataType = "int",
            });
            withNested.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "ItemNameLabel", ControlType = "Label", FieldName = "_itemNameLabel",
                Kind = GodotDesignerBindingKind.Data, Target = "TooltipText", MemberName = "SelectedItem.Stats.Label", DataType = "string",
            });
            withNested.Bindings[5].ConverterType = "ShopConverters";
            var nestedRun = GodotDesignerWorkspace.Run(root, withNested, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: true);
            Check(nestedRun.Success, "Valid nested path should succeed: " + string.Join("; ", nestedRun.Diagnostics));
            Check(nestedRun.Diagnostics.Count(d => d.Code == "OBFD213" && d.NodePath == "ProgressBar") == 1,
                "Nested path with plain AUIView first segment must summarize OBFD213 once.");
            Check(nestedRun.Diagnostics.Count(d => d.Code == "OBFD213" && d.Target == "ItemNameLabel#TooltipText") == 1,
                "Namespace-nested type Game.UI.ShopItemInfo.StatsInfo must resolve cleanly with single OBFD213 summary.");
            var nestedWindowGen = nestedRun.Files.Single(f => f.Role == GodotGeneratedFileRole.WindowGenerated).Content;
            Check(nestedWindowGen.Contains("typeof(global::Game.UI.ShopConverters)"),
                "Short converter names must resolve in the View namespace.");
            Check(nestedWindowGen.Contains("UIBindDataAttribute(\"SelectedItem.DetailPrice\""),
                "Nested path must be emitted as a dotted string literal.");
            var nestedRerun = GodotDesignerWorkspace.Run(root, withNested, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false);
            Check(nestedRerun.Success && nestedRerun.Files.All(f => !f.IsModified),
                "Nested path regeneration must be idempotent: " + string.Join("; ", nestedRerun.Diagnostics));

            // Plain root + unresolved intermediate type must emit EXACTLY ONE OBFD213 (M1).
            var unresolvedNested = GodotDesignerMetadataCodec.Clone(withNested);
            unresolvedNested.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "StockLabel", ControlType = "Label", FieldName = "_stockLabel",
                Kind = GodotDesignerBindingKind.Data, Target = "TooltipText", MemberName = "ExternalItem.Price", DataType = "int", Format = "{0}",
            });
            var unresolvedRun = GodotDesignerWorkspace.Run(root, unresolvedNested, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false);
            Check(unresolvedRun.Success && unresolvedRun.Diagnostics.Count(d => d.Code == "OBFD213" && d.Target == "StockLabel#TooltipText") == 1,
                "Plain root + unresolved intermediate type must emit exactly one summarized OBFD213.");

            // TwoWay nested path through struct intermediate segment must fail OBFD115 (M3).
            var structTwoWay = GodotDesignerMetadataCodec.Clone(withNested);
            structTwoWay.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "PriceInput", ControlType = "LineEdit", FieldName = "_priceInput",
                Kind = GodotDesignerBindingKind.Data, Target = "PlaceholderText", MemberName = "Box.Amount", DataType = "int", Mode = GodotDesignerBindMode.OneWay,
            });
            // Remove existing PriceInput bindings to test TwoWay through struct cleanly.
            structTwoWay.Bindings.RemoveAll(b => b.NodePath == "PriceInput");
            structTwoWay.Bindings.Add(new GodotDesignerBindingEntry
            {
                NodePath = "PriceInput", ControlType = "LineEdit", FieldName = "_priceInput",
                Kind = GodotDesignerBindingKind.Data, MemberName = "Box.Amount", DataType = "int", Mode = GodotDesignerBindMode.TwoWay,
            });
            Check(GodotDesignerWorkspace.Run(root, structTwoWay, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false)
                .Diagnostics.Any(d => d.Code == "OBFD115" && d.NodePath == "PriceInput"),
                "TwoWay nested path through struct must fail OBFD115.");

            // Missing nested segment must fail with OBFD128 pinpointing the exact row.
            var badSeg = GodotDesignerMetadataCodec.Clone(withNested);
            badSeg.Bindings.Last().MemberName = "SelectedItem.Stats.Missing";
            var missingLeaf = GodotDesignerWorkspace.Run(root, badSeg, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false);
            Check(!missingLeaf.Success && missingLeaf.Diagnostics.Any(d => d.Code == "OBFD128" && d.BindingIndex == badSeg.Bindings.Count - 1),
                "A missing leaf on an unqualified nested type must fail validation: " + string.Join("; ", missingLeaf.Diagnostics));
            badSeg.Bindings.Last().MemberName = "SelectedItem.Missing";
            Check(GodotDesignerWorkspace.Run(root, badSeg, "res://UI/Shop/ShopWindow.tscn", paramNodes, write: false)
                .Diagnostics.Any(d => d.Code == "OBFD128" && d.Target == "ItemNameLabel#TooltipText" && d.BindingIndex == badSeg.Bindings.Count - 1),
                "Missing nested segment must fail with OBFD128.");

            // Bridge multi-target inspect/bind/set/remove checks (including M7A, M7B, L10, L11).
            File.WriteAllText(Path.Combine(root, "UI", "Shop", "ShopWindow.cs"),
                File.ReadAllText(Path.Combine(root, "UI", "Shop", "ShopWindow.cs"))
                    .Replace("private Color RarityColor", "public override void _Ready() { base._Ready(); }\nprivate Color RarityColor"));
            var bridgePort = new SmokeScenePort(root, "res://UI/Shop/ShopWindow.tscn", "ShopWindow", nodes, GodotDesignerMetadataCodec.Serialize(shopConfig));
            var insp = GodotDesignerBridge.Handle("inspect", "{}", bridgePort);
            Check(insp.Ok, "Bridge inspect failed.");
            using var inspDoc = JsonDocument.Parse(insp.PayloadJson);
            var stockMember = inspDoc.RootElement.GetProperty("members").EnumerateArray()
                .Single(m => m.GetProperty("name").GetString() == "PlainStock");
            Check(stockMember.GetProperty("observability").GetString() == "Unobservable" &&
                !string.IsNullOrEmpty(stockMember.GetProperty("refreshHint").GetString()),
                "Inspect must annotate PlainStock observability and refreshHint.");
            Check(inspDoc.RootElement.GetProperty("canExecuteMethods").EnumerateArray()
                .Any(m => m.GetProperty("name").GetString() == "CanBuy"), "Inspect must expose CanBuy.");
            Check(!inspDoc.RootElement.GetProperty("localConverters").EnumerateArray()
                .Any(m => m.GetProperty("name").GetString() is "_Ready" or "OnBindingParseError"),
                "Inspect localConverters must exclude _Ready and OnBindingParseError.");

            var ambigSet = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"set","nodePath":"ItemNameLabel","format":"{0}!"}]}""", bridgePort);
            Check(!ambigSet.Ok, "Ambiguous set on multi-target node without matchTarget must fail.");

            var targetedSet = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"set","nodePath":"ItemNameLabel","matchTarget":"","format":"商品: {0}"}]}""", bridgePort);
            Check(targetedSet.Ok, "Targeted set on default target must succeed: " + targetedSet.PayloadJson);

            var fallbackTargetSet = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"set","nodePath":"ItemNameLabel","target":"Visible","memberName":"HasSelection"}]}""", bridgePort);
            Check(fallbackTargetSet.Ok, "Set disambiguating multi-target node by target must succeed: " + fallbackTargetSet.PayloadJson);

            var nullMapOp = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"set","nodePath":"RarityLabel","matchTarget":"","map":[{"value":null}]}]}""", bridgePort);
            Check(!nullMapOp.Ok, "Map op with null Value must be rejected.");

            var badBadgePort = new SmokeScenePort(root, "res://UI/Shop/ShopWindow.tscn", "ShopWindow", nodes, GodotDesignerMetadataCodec.Serialize(new GodotDesignerConfig
            {
                Namespace = "Game.UI", ViewName = "ShopView", WindowName = "ShopWindow",
                ContractName = "IShopContract", ArchitectureType = "Game.ShopArch", ScriptDirectory = "UI/Shop",
            }));
            var addColorNoKind = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"add","nodePath":"BadgeRect","controlType":"ColorRect","target":"Visible","memberName":"HasSelection","dataType":"bool"}]}""", badBadgePort);
            Check(addColorNoKind.Ok, "Adding ColorRect with explicit target and omitted kind must succeed: " + addColorNoKind.PayloadJson);

            var targetedAdd = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"add","nodePath":"BuyButton","target":"TooltipText","memberName":"ItemName","dataType":"string"}]}""", bridgePort);
            Check(targetedAdd.Ok, "Adding explicit TooltipText target to Button must succeed: " + targetedAdd.PayloadJson);

            var targetedRemove = GodotDesignerBridge.Handle("bind",
                """{"operations":[{"op":"remove","nodePath":"BuyButton","matchTarget":"TooltipText"}]}""", bridgePort);
            Check(targetedRemove.Ok, "Removing explicit TooltipText target from Button must succeed: " + targetedRemove.PayloadJson);
        }
        finally
        {
            project.Delete(recursive: true);
        }
    }
}
