#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ObFramework.Editor.Core;
using ObFramework.GodotEditor.Designer;

[Tool]
public partial class ObfUiDesignerDock : EditorDock
{
    private static readonly string[] Levels = { "Scene", "Common", "Overlay" };
    private static readonly string[] DataTypes = GodotDesignerControlCatalog.AllDataTypes;

    private EditorPlugin? _plugin;
    private EditorSelection? _selection;
    private bool _subscribed;
    private bool _updatingUi;
    private bool _preview;
    private Button _applyPreview = null!;
    private Button _cancelPreview = null!;
    private CheckButton _component = null!;

    private Node? _sceneRoot;
    private string _sceneFilePath = string.Empty;
    private Node? _windowRoot;
    private readonly List<Node> _windowCandidates = new();

    private GodotDesignerConfig _config = new();
    private List<GodotDesignerDiagnostic> _diagnostics = new();
    private int _selectedIndex = -1;
    private Dictionary<string, ViewDeclarations.Member> _viewMembers = new();
    private Dictionary<string, List<ViewDeclarations.MethodSignature>> _viewMethods = new();
    private Dictionary<string, List<ViewDeclarations.MethodSignature>> _windowMethods = new();
    private Dictionary<string, List<string>> _notifyPropertySources = new();
    private string _indexedView = string.Empty;

    // Top controls
    private Label _scenePathLabel = null!;
    private OptionButton _windowSelector = null!;
    private Button _useSelectedWindowButton = null!;
    private CheckButton _toggleContextButton = null!;
    private VBoxContainer _contextPanel = null!;
    private LineEdit _viewNameEdit = null!;
    private LineEdit _windowNameEdit = null!;
    private LineEdit _namespaceEdit = null!;
    private LineEdit _contractNameEdit = null!;
    private LineEdit _architectureEdit = null!;
    private OptionButton _levelOption = null!;
    private LineEdit _scriptDirEdit = null!;
    private Button _saveConfigButton = null!;
    private Button _validateButton = null!;
    private Button _generateButton = null!;
    private Button _attachScriptButton = null!;
    private Label _validationBadge = null!;

    // Body controls
    private TabContainer _tabs = null!;
    private Button _addSelectedButton = null!;
    private Button _addTargetButton = null!;
    private Button _refreshButton = null!;
    private Tree _bindingTree = null!;
    private VBoxContainer _editorPanel = null!;
    private Label _editorEmptyLabel = null!;
    private Label _entryNodeLabel = null!;
    private Button _locateNodeButton = null!;
    private Button _replaceNodeButton = null!;
    private Label _entryControlTypeLabel = null!;
    private LineEdit _entryFieldEdit = null!;
    private OptionButton _entryKindOption = null!;
    private LineEdit _entryTargetEdit = null!;
    private OptionButton _entryTargetPresetOption = null!;
    private LineEdit _entryMemberEdit = null!;
    private OptionButton _existingMemberOption = null!;
    private Label _refreshHintLabel = null!;
    private LineEdit _entryDataTypeEdit = null!;
    private OptionButton _entryDataTypeOption = null!;
    private OptionButton _entryModeOption = null!;
    private VBoxContainer _transformPanel = null!;
    private LineEdit _entryFormatEdit = null!;
    private CheckBox _entryInvertCheck = null!;
    private OptionButton _entryTrueKindOption = null!;
    private LineEdit _entryTrueValueEdit = null!;
    private OptionButton _entryFalseKindOption = null!;
    private LineEdit _entryFalseValueEdit = null!;
    private OptionButton _entryDefaultKindOption = null!;
    private LineEdit _entryDefaultValueEdit = null!;
    private TextEdit _entryMapEdit = null!;
    private OptionButton _localConverterOption = null!;
    private LineEdit _entryConverterEdit = null!;
    private LineEdit _entryConvertBackEdit = null!;
    private LineEdit _entryConverterTypeEdit = null!;
    private VBoxContainer _commandPanel = null!;
    private CheckBox _entryAsyncCheck = null!;
    private CheckBox _entryAllowConcurrentCheck = null!;
    private CheckBox _entryCancelOnCloseCheck = null!;
    private LineEdit _entryCommandParamEdit = null!;
    private OptionButton _canExecuteOption = null!;
    private LineEdit _entryCanExecuteEdit = null!;
    private LineEdit _entryCanExecuteDepsEdit = null!;
    private Button _removeBindingButton = null!;
    private ItemList _eventCommandList = null!;

    // Bottom controls
    private Label _countLabel = null!;
    private ItemList _diagnosticList = null!;
    private Label _resultLabel = null!;

    public ObfUiDesignerDock()
    {
        Name = "ObfUiDesignerDock";
        Title = "OBF UI Designer";
        LayoutKey = "obf_ui_designer";
        Global = true;
        Closable = true;
        DefaultSlot = DockSlot.RightUl;
        AvailableLayouts = DockLayout.All;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        BuildUi();
    }

    public void AttachPlugin(EditorPlugin plugin)
    {
        if (_subscribed && ReferenceEquals(_plugin, plugin))
            return;
        DetachPlugin();
        _plugin = plugin;
        _selection = EditorInterface.Singleton.GetSelection();
        _plugin.SceneChanged += OnSceneChanged;
        _plugin.SceneClosed += OnSceneClosed;
        _selection.SelectionChanged += OnSelectionChanged;
        _subscribed = true;
        LoadSceneContext(EditorInterface.Singleton.GetEditedSceneRoot());
    }

    public void DetachPlugin()
    {
        if (_subscribed)
        {
            if (_plugin != null && GodotObject.IsInstanceValid(_plugin))
            {
                _plugin.SceneChanged -= OnSceneChanged;
                _plugin.SceneClosed -= OnSceneClosed;
            }
            if (_selection != null && GodotObject.IsInstanceValid(_selection))
                _selection.SelectionChanged -= OnSelectionChanged;
            _subscribed = false;
        }
        _plugin = null;
        _selection = null;
        ClearSceneContext();
    }

    public override void _ExitTree()
    {
        DetachPlugin();
        base._ExitTree();
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        return TryExtractDroppedNodes(data).Count > 0;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        var nodes = TryExtractDroppedNodes(data);
        if (nodes.Count > 0)
            AddControls(nodes);
    }

    private void BuildUi()
    {
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        AddChild(scroll);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        scroll.AddChild(root);

        BuildTopSection(root);
        root.AddChild(new HSeparator());
        BuildBodySection(root);
        root.AddChild(new HSeparator());
        BuildBottomSection(root);
    }

    private void BuildTopSection(VBoxContainer parent)
    {
        var sceneRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sceneRow.AddChild(new Label { Text = "场景:" });
        _scenePathLabel = new Label
        {
            Text = "(无场景)",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        sceneRow.AddChild(_scenePathLabel);
        parent.AddChild(sceneRow);

        var windowRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        windowRow.AddChild(new Label { Text = "窗口节点:" });
        _windowSelector = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false };
        _windowSelector.ItemSelected += OnWindowSelected;
        windowRow.AddChild(_windowSelector);
        _useSelectedWindowButton = new Button { Text = "用选中", TooltipText = "使用 SceneTree 当前选中的 Control 节点作为 UIWindow 根节点" };
        _useSelectedWindowButton.Pressed += OnUseSelectedWindowPressed;
        windowRow.AddChild(_useSelectedWindowButton);
        parent.AddChild(windowRow);

        _toggleContextButton = new CheckButton
        {
            Text = "窗口或组件 / View 配置",
            ButtonPressed = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _toggleContextButton.Toggled += pressed => _contextPanel.Visible = pressed;
        parent.AddChild(_toggleContextButton);

        _contextPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        parent.AddChild(_contextPanel);

        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _contextPanel.AddChild(grid);

        grid.AddChild(new Label { Text = "根节点类型:" });
        _component = new CheckButton { Text = "作为组件" };
        _component.Toggled += pressed => OnContextFieldChanged(string.Empty);
        grid.AddChild(_component);
        _viewNameEdit = AddFieldRow(grid, "View:", "例如 PlayerView", OnContextFieldChanged);
        _windowNameEdit = AddFieldRow(grid, "表现类:", "例如 PlayerWindow", OnContextFieldChanged);
        _namespaceEdit = AddFieldRow(grid, "命名空间:", "例如 Game.UI", OnContextFieldChanged);
        _contractNameEdit = AddFieldRow(grid, "Contract:", "例如 IPlayerContract", OnContextFieldChanged);
        _architectureEdit = AddFieldRow(grid, "Architecture:", "例如 Game.GameArchitecture", OnContextFieldChanged);

        grid.AddChild(new Label { Text = "UI 层级:" });
        _levelOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var level in Levels)
            _levelOption.AddItem(level);
        _levelOption.ItemSelected += _ => OnContextFieldChanged(string.Empty);
        grid.AddChild(_levelOption);

        _scriptDirEdit = AddFieldRow(grid, "脚本目录:", "相对于 res://，如 UI", OnContextFieldChanged);

        var actions = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _saveConfigButton = new Button { Text = "写入场景元数据", TooltipText = "将当前配置写入窗口节点的 metadata/obf_ui_designer 并标记场景未保存" };
        _saveConfigButton.Pressed += OnSaveConfigPressed;
        actions.AddChild(_saveConfigButton);

        _validateButton = new Button { Text = "校验" };
        _validateButton.Pressed += OnValidatePressed;
        actions.AddChild(_validateButton);

        _generateButton = new Button { Text = "生成代码" };
        _generateButton.Pressed += OnGeneratePressed;
        actions.AddChild(_generateButton);

        _attachScriptButton = new Button { Text = "附加脚本", TooltipText = "将已生成的 <Window>.cs 附加到当前窗口根节点（需先生成并编译）" };
        _attachScriptButton.Pressed += OnAttachScriptPressed;
        actions.AddChild(_attachScriptButton);
        parent.AddChild(actions);

        _validationBadge = new Label
        {
            Text = "未打开场景",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        parent.AddChild(_validationBadge);
    }

    private void BuildBodySection(VBoxContainer parent)
    {
        _tabs = new TabContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        parent.AddChild(_tabs);

        var bindingTab = new VBoxContainer
        {
            Name = "控件与数据",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _tabs.AddChild(bindingTab);

        var toolbar = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _addSelectedButton = new Button { Text = "预览选中控件", TooltipText = "将 SceneTree 中选中的受支持控件加入绑定列表" };
        _addSelectedButton.Pressed += OnAddSelectedControlsPressed;
        toolbar.AddChild(_addSelectedButton);

        _addTargetButton = new Button { Text = "添加目标", TooltipText = "为当前选中绑定的同一控件添加另一个 Target 数据绑定" };
        _addTargetButton.Pressed += OnAddTargetPressed;
        toolbar.AddChild(_addTargetButton);

        _applyPreview = new Button { Text = "应用预览" };
        _applyPreview.Pressed += OnApplyPreviewPressed;
        toolbar.AddChild(_applyPreview);
        _cancelPreview = new Button { Text = "取消预览" };
        _cancelPreview.Pressed += OnCancelPreviewPressed;
        toolbar.AddChild(_cancelPreview);
        _refreshButton = new Button { Text = "刷新校验", TooltipText = "重新扫描当前场景节点并校验所有绑定引用" };
        _refreshButton.Pressed += OnRefreshPressed;
        toolbar.AddChild(_refreshButton);
        bindingTab.AddChild(toolbar);

        bindingTab.AddChild(new Label
        {
            Text = "从场景树拖入控件或带组件配置的子节点，预览时可逐行修改或忽略。",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });

        _bindingTree = new Tree
        {
            Columns = 7,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 148),
        };
        _bindingTree.SetDragForwarding(default, Callable.From<Vector2, Variant, bool>(_CanDropData),
            Callable.From<Vector2, Variant>(_DropData));
        _bindingTree.SetColumnTitle(0, "节点");
        _bindingTree.SetColumnTitle(1, "控件");
        _bindingTree.SetColumnTitle(2, "目标");
        _bindingTree.SetColumnTitle(3, "属性/命令");
        _bindingTree.SetColumnTitle(4, "类型");
        _bindingTree.SetColumnTitle(5, "模式");
        _bindingTree.SetColumnTitle(6, "状态");
        int[] columnWeights = { 3, 2, 2, 3, 2, 2, 2 };
        for (var col = 0; col < 7; col++)
        {
            _bindingTree.SetColumnExpand(col, true);
            _bindingTree.SetColumnExpandRatio(col, columnWeights[col]);
            _bindingTree.SetColumnClipContent(col, true);
        }
        _bindingTree.ItemSelected += OnBindingTreeItemSelected;
        bindingTab.AddChild(_bindingTree);

        bindingTab.AddChild(new Label { Text = "当前绑定配置:" });

        _editorEmptyLabel = new Label
        {
            Text = "选择一条绑定以编辑节点引用、数据属性、类型与绑定模式。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        bindingTab.AddChild(_editorEmptyLabel);

        _editorPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        bindingTab.AddChild(_editorPanel);

        var nodeRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryNodeLabel = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        nodeRow.AddChild(_entryNodeLabel);
        _locateNodeButton = new Button { Text = "定位" };
        _locateNodeButton.Pressed += OnLocateEntryNodePressed;
        nodeRow.AddChild(_locateNodeButton);
        _replaceNodeButton = new Button { Text = "替换为选中" };
        _replaceNodeButton.Pressed += OnReplaceEntryNodePressed;
        nodeRow.AddChild(_replaceNodeButton);
        _editorPanel.AddChild(nodeRow);

        var editGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _editorPanel.AddChild(editGrid);

        editGrid.AddChild(new Label { Text = "控件类型:" });
        _entryControlTypeLabel = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        editGrid.AddChild(_entryControlTypeLabel);

        _entryFieldEdit = AddFieldRow(editGrid, "字段名:", "_playerNameInput", _ => CommitSelectedEntryEdit("修改绑定字段名"));

        editGrid.AddChild(new Label { Text = "绑定种类:" });
        _entryKindOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryKindOption.AddItem("Data", (int)GodotDesignerBindingKind.Data);
        _entryKindOption.AddItem("Command", (int)GodotDesignerBindingKind.Command);
        _entryKindOption.AddItem("子组件", (int)GodotDesignerBindingKind.Component);
        _entryKindOption.ItemSelected += _ => OnEntryKindChanged();
        editGrid.AddChild(_entryKindOption);

        editGrid.AddChild(new Label { Text = "复用已有属性:" });
        _existingMemberOption = new OptionButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false,
            ClipText = true,
        };
        _existingMemberOption.ItemSelected += OnExistingMemberPicked;
        editGrid.AddChild(_existingMemberOption);

        _entryMemberEdit = AddFieldRow(editGrid, "属性/命令名:", "例如 PlayerName", _ => CommitSelectedEntryEdit("修改绑定属性名"));

        editGrid.AddChild(new Label { Text = "目标属性(Target):" });
        var targetBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryTargetPresetOption = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new Vector2(92, 0) };
        _entryTargetPresetOption.AddItem("(默认)");
        foreach (var targetName in GodotDesignerControlCatalog.CommonTargets)
            _entryTargetPresetOption.AddItem(targetName);
        _entryTargetPresetOption.ItemSelected += OnTargetPresetPicked;
        targetBox.AddChild(_entryTargetPresetOption);
        _entryTargetEdit = new LineEdit { PlaceholderText = "留空使用默认目标，如 Visible / Modulate", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryTargetEdit.TextSubmitted += _ => CommitSelectedEntryEdit("修改目标属性");
        _entryTargetEdit.FocusExited += () => CommitSelectedEntryEdit("修改目标属性");
        targetBox.AddChild(_entryTargetEdit);
        editGrid.AddChild(targetBox);

        editGrid.AddChild(new Label { Text = "数据类型:" });
        var typeBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryDataTypeOption = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new Vector2(92, 0) };
        _entryDataTypeOption.AddItem("(自定义)");
        foreach (var dataType in DataTypes)
            _entryDataTypeOption.AddItem(dataType);
        _entryDataTypeOption.AddItem("bool?");
        _entryDataTypeOption.ItemSelected += OnDataTypePresetPicked;
        typeBox.AddChild(_entryDataTypeOption);
        _entryDataTypeEdit = new LineEdit { PlaceholderText = "如 int / decimal / Game.UI.Rarity", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryDataTypeEdit.TextSubmitted += _ => CommitSelectedEntryEdit("修改绑定数据类型");
        _entryDataTypeEdit.FocusExited += () => CommitSelectedEntryEdit("修改绑定数据类型");
        typeBox.AddChild(_entryDataTypeEdit);
        editGrid.AddChild(typeBox);

        editGrid.AddChild(new Label { Text = "绑定模式:" });
        _entryModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryModeOption.AddItem("OneWay", (int)GodotDesignerBindMode.OneWay);
        _entryModeOption.AddItem("TwoWay", (int)GodotDesignerBindMode.TwoWay);
        _entryModeOption.ItemSelected += _ => CommitSelectedEntryEdit("修改绑定模式");
        editGrid.AddChild(_entryModeOption);

        _refreshHintLabel = new Label
        {
            Visible = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _editorPanel.AddChild(_refreshHintLabel);

        _transformPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _editorPanel.AddChild(_transformPanel);
        var transformGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _transformPanel.AddChild(transformGrid);
        _entryFormatEdit = AddFieldRow(transformGrid, "Format (可选):", "留空使用默认转换，如 金币: {0}", _ => CommitSelectedEntryEdit("修改绑定格式"));

        transformGrid.AddChild(new Label { Text = "布尔取反:" });
        _entryInvertCheck = new CheckBox { Text = "Invert" };
        _entryInvertCheck.Toggled += _ => CommitSelectedEntryEdit("修改布尔取反");
        transformGrid.AddChild(_entryInvertCheck);

        (_entryTrueKindOption, _entryTrueValueEdit) = AddConstantRow(transformGrid, "TrueValue:", "真值常量");
        (_entryFalseKindOption, _entryFalseValueEdit) = AddConstantRow(transformGrid, "FalseValue:", "假值常量");
        (_entryDefaultKindOption, _entryDefaultValueEdit) = AddConstantRow(transformGrid, "DefaultValue:", "缺省/空值常量");

        transformGrid.AddChild(new Label { Text = "枚举 Map:" });
        _entryMapEdit = new TextEdit
        {
            PlaceholderText = "每行一项：Game.UI.Rarity.Rare = 稀有\n枚举值用 enum(Game.UI.Style.Gold)，类型用 typeof(int)",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 56),
        };
        _entryMapEdit.FocusExited += () => CommitSelectedEntryEdit("修改枚举映射");
        transformGrid.AddChild(_entryMapEdit);

        transformGrid.AddChild(new Label { Text = "本地转换方法:" });
        _localConverterOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        _localConverterOption.ItemSelected += OnLocalConverterPicked;
        transformGrid.AddChild(_localConverterOption);
        _entryConverterEdit = AddFieldRow(transformGrid, "Converter:", "本地或静态方法名", _ => CommitSelectedEntryEdit("修改 Converter"));
        _entryConvertBackEdit = AddFieldRow(transformGrid, "ConvertBack:", "TwoWay 反向方法名", _ => CommitSelectedEntryEdit("修改 ConvertBack"));
        _entryConverterTypeEdit = AddFieldRow(transformGrid, "ConverterType:", "留空使用当前窗口，如 Game.UI.ShopConverters", _ => CommitSelectedEntryEdit("修改 ConverterType"));

        _commandPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _editorPanel.AddChild(_commandPanel);
        var commandGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _commandPanel.AddChild(commandGrid);
        commandGrid.AddChild(new Label { Text = "异步选项:" });
        var asyncBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entryAsyncCheck = new CheckBox { Text = "Async" };
        _entryAsyncCheck.Toggled += _ => CommitSelectedEntryEdit("修改命令异步标志");
        asyncBox.AddChild(_entryAsyncCheck);
        _entryAllowConcurrentCheck = new CheckBox { Text = "允许并发" };
        _entryAllowConcurrentCheck.Toggled += _ => CommitSelectedEntryEdit("修改命令并发标志");
        asyncBox.AddChild(_entryAllowConcurrentCheck);
        _entryCancelOnCloseCheck = new CheckBox { Text = "关闭取消", ButtonPressed = true };
        _entryCancelOnCloseCheck.Toggled += _ => CommitSelectedEntryEdit("修改命令关闭取消");
        asyncBox.AddChild(_entryCancelOnCloseCheck);
        commandGrid.AddChild(asyncBox);
        _entryCommandParamEdit = AddFieldRow(commandGrid, "命令参数类型:", "Button 留空；输入/开关/滑条可填如 int / string", _ => CommitSelectedEntryEdit("修改命令参数类型"));
        commandGrid.AddChild(new Label { Text = "已有 CanExecute:" });
        _canExecuteOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        _canExecuteOption.ItemSelected += OnCanExecutePicked;
        commandGrid.AddChild(_canExecuteOption);
        _entryCanExecuteEdit = AddFieldRow(commandGrid, "CanExecute:", "如 CanBuy", _ => CommitSelectedEntryEdit("修改 CanExecute"));
        _entryCanExecuteDepsEdit = AddFieldRow(commandGrid, "CanExecute 依赖:", "逗号分隔属性名，如 Gold, Price", _ => CommitSelectedEntryEdit("修改 CanExecute 依赖"));

        _removeBindingButton = new Button { Text = "删除当前绑定" };
        _removeBindingButton.Pressed += OnRemoveBindingPressed;
        _editorPanel.AddChild(_removeBindingButton);

        var eventTab = new VBoxContainer
        {
            Name = "事件与子组件",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        eventTab.AddChild(new Label
        {
            Text = "点击条目编辑按钮命令或子组件引用。创建子组件时，选中其根节点，点击「用选中」，勾选「作为组件」并保存，再切回父级拖入该节点。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        _eventCommandList = new ItemList
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 80),
        };
        _eventCommandList.ItemSelected += OnEventCommandItemSelected;
        eventTab.AddChild(_eventCommandList);
        _tabs.AddChild(eventTab);
    }

    private void BuildBottomSection(VBoxContainer parent)
    {
        var summaryRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _countLabel = new Label { Text = "已绑定控件: 0", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        summaryRow.AddChild(_countLabel);
        parent.AddChild(summaryRow);

        parent.AddChild(new Label { Text = "校验结果（点击可定位节点）:" });
        _diagnosticList = new ItemList
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 80),
        };
        _diagnosticList.ItemSelected += OnDiagnosticSelected;
        parent.AddChild(_diagnosticList);

        _resultLabel = new Label
        {
            Text = "就绪。",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        parent.AddChild(_resultLabel);
    }

    private (OptionButton Kind, LineEdit Value) AddConstantRow(GridContainer grid, string label, string placeholder)
    {
        grid.AddChild(new Label { Text = label });
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var kind = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new Vector2(88, 0) };
        kind.AddItem("(未设)", 0);
        kind.AddItem("string", 1);
        kind.AddItem("bool", 2);
        kind.AddItem("int", 3);
        kind.AddItem("long", 4);
        kind.AddItem("float", 5);
        kind.AddItem("double", 6);
        kind.AddItem("char", 7);
        kind.AddItem("null", 8);
        kind.AddItem("enum", 9);
        kind.AddItem("type", 10);
        kind.ItemSelected += _ => CommitSelectedEntryEdit("修改转换常量");
        row.AddChild(kind);
        var value = new LineEdit { PlaceholderText = placeholder, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        value.TextSubmitted += _ => CommitSelectedEntryEdit("修改转换常量");
        value.FocusExited += () => CommitSelectedEntryEdit("修改转换常量");
        row.AddChild(value);
        grid.AddChild(row);
        return (kind, value);
    }

    private static LineEdit AddFieldRow(GridContainer grid, string label, string placeholder, Action<string> onSubmitted)
    {
        grid.AddChild(new Label { Text = label });
        var edit = new LineEdit
        {
            PlaceholderText = placeholder,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        edit.TextSubmitted += text => onSubmitted(text);
        edit.FocusExited += () => onSubmitted(edit.Text);
        grid.AddChild(edit);
        return edit;
    }

    private void OnSceneChanged(Node sceneRoot) => LoadSceneContext(sceneRoot);

    private void OnSceneClosed(string filepath)
    {
        if (string.Equals(_sceneFilePath, filepath, StringComparison.OrdinalIgnoreCase))
            ClearSceneContext();
    }

    private void OnSelectionChanged()
    {
        UpdateWindowActionStates();
    }

    private void ClearSceneContext()
    {
        _sceneRoot = null;
        _sceneFilePath = string.Empty;
        _windowRoot = null;
        _windowCandidates.Clear();
        _preview = false;
        _config = new GodotDesignerConfig();
        _diagnostics = new List<GodotDesignerDiagnostic>();
        _selectedIndex = -1;
        RefreshUi();
    }

    private void LoadSceneContext(Node? sceneRoot)
    {
        _sceneRoot = sceneRoot != null && GodotObject.IsInstanceValid(sceneRoot) ? sceneRoot : null;
        _sceneFilePath = _sceneRoot?.SceneFilePath ?? string.Empty;
        _windowCandidates.Clear();
        _selectedIndex = -1;

        if (_sceneRoot == null)
        {
            ClearSceneContext();
            return;
        }

        CollectWindowCandidates(_sceneRoot, _windowCandidates);
        _windowRoot = _windowCandidates.FirstOrDefault(node => node.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
            ?? _windowCandidates.FirstOrDefault();

        LoadConfigFromWindowRoot();
        RefreshDiagnostics();
        RefreshUi();
    }

    public void RefreshFromExternalChange(Node windowRoot)
    {
        if (!GodotObject.IsInstanceValid(windowRoot))
            return;
        if (ReferenceEquals(windowRoot, _windowRoot))
        {
            LoadConfigFromWindowRoot();
            RefreshDiagnostics();
            RefreshUi();
        }
    }

    private static void CollectWindowCandidates(Node node, List<Node> results) =>
        ObFramework.GodotEditor.GodotUiControlResolver.CollectWindowCandidates(node, results);

    private void LoadConfigFromWindowRoot()
    {
        _preview = false;
        _config = new GodotDesignerConfig();
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return;

        if (_windowRoot.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
        {
            var raw = _windowRoot.GetMeta(GodotDesignerMetadataCodec.MetadataKey).AsString();
            if (GodotDesignerMetadataCodec.TryDeserialize(raw, out var parsed, out var error))
            {
                _config = parsed;
                return;
            }
            _resultLabel.Text = $"警告：元数据解析失败 - {error}";
        }

        // Seed sensible defaults from the chosen root node name without writing anything until edited/saved.
        _config = GodotDesignerBridge.SeedDefaults(_windowRoot.Name.ToString(), _sceneFilePath);
    }

    private void OnWindowSelected(long index)
    {
        if (_updatingUi || index < 0 || index >= _windowSelector.ItemCount)
            return;
        var candidate = _windowCandidates[_windowSelector.GetItemId((int)index)];
        if (!GodotObject.IsInstanceValid(candidate))
        {
            LoadSceneContext(EditorInterface.Singleton.GetEditedSceneRoot());
            return;
        }
        _windowRoot = candidate;
        _selectedIndex = -1;
        LoadConfigFromWindowRoot();
        RefreshDiagnostics();
        RefreshUi();
    }

    private void OnUseSelectedWindowPressed()
    {
        if (_sceneRoot == null || _selection == null)
            return;
        var selected = _selection.GetSelectedNodes();
        var control = selected.OfType<Control>().FirstOrDefault(n =>
            GodotObject.IsInstanceValid(n) && (n == _sceneRoot || _sceneRoot.IsAncestorOf(n)));
        if (control == null)
        {
            _resultLabel.Text = "请先在 SceneTree 中选中当前场景内的一个 Control 节点作为窗口根节点。";
            return;
        }
        if (!_windowCandidates.Contains(control))
            _windowCandidates.Add(control);
        _windowRoot = control;
        _selectedIndex = -1;
        LoadConfigFromWindowRoot();
        RefreshDiagnostics();
        RefreshUi();
    }

    private void OnContextFieldChanged(string _)
    {
        if (_updatingUi || _windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return;

        CommitConfig(ReadContextFields(), "OBF: 更新 UI Designer 上下文配置");
    }

    private GodotDesignerConfig ReadContextFields()
    {
        var next = GodotDesignerMetadataCodec.Clone(_config);
        next.IsComponent = _component.ButtonPressed;
        next.ViewName = _viewNameEdit.Text.Trim();
        next.WindowName = _windowNameEdit.Text.Trim();
        next.Namespace = _namespaceEdit.Text.Trim();
        next.ContractName = _contractNameEdit.Text.Trim();
        next.ArchitectureType = _architectureEdit.Text.Trim();
        next.Level = _levelOption.Selected >= 0 && _levelOption.Selected < Levels.Length ? Levels[_levelOption.Selected] : "Common";
        next.ScriptDirectory = _scriptDirEdit.Text.Trim();

        return next;
    }

    private void OnSaveConfigPressed()
    {
        if (_preview) return;
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
        {
            _resultLabel.Text = "没有可写入元数据的窗口根节点。";
            return;
        }
        CommitConfig(ReadContextFields(), "OBF: 保存 UI Designer 绑定配置", persistDefaults: true);
        if (!_preview) _resultLabel.Text = $"已将配置写入 '{_windowRoot.Name}' 的 metadata/{GodotDesignerMetadataCodec.MetadataKey}，请保存场景（Ctrl+S）。";
    }

    private void OnAddSelectedControlsPressed()
    {
        if (_selection == null)
            return;
        var nodes = _selection.GetSelectedNodes().OfType<Node>().ToList();
        AddControls(nodes);
    }

    private void AddControls(IReadOnlyList<Node> nodes)
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
        {
            _resultLabel.Text = "请先选择一个有效的窗口根节点。";
            return;
        }

        var candidates = nodes.Where(n => GodotObject.IsInstanceValid(n) && _windowRoot.IsAncestorOf(n))
            .Select(n => new GodotDesignerSceneNodeInfo(_windowRoot.GetPathTo(n).ToString(),
                ResolveSupportedControlType(n) ?? string.Empty))
            .Where(n => n.ControlType.Length > 0).ToList();
        var context = ReadContextFields();
        var probe = GodotDesignerMetadataCodec.Clone(context);
        probe.Bindings.Clear();
        var members = RunDesigner(probe, write: false).Members;
        var next = GodotDesignerBatch.Preview(context, candidates, members);
        var added = next.Bindings.Count - context.Bindings.Count;
        if (added == 0)
        {
            _resultLabel.Text = "没有新候选。已配置、根节点以外或不支持的控件会被跳过。";
            RunDesigner(context, write: false);
            RefreshUi();
            return;
        }
        _selectedIndex = context.Bindings.Count;
        ShowPreview(next);
        _resultLabel.Text = $"新增 {added} 个候选，跳过 {nodes.Count - added} 个。可修改或忽略，应用后才写入。";
    }

    private void ShowPreview(GodotDesignerConfig draft)
    {
        _preview = true;
        _config = draft;
        RunDesigner(draft, write: false);
        RefreshUi();
    }

    private void OnApplyPreviewPressed()
    {
        if (!_preview) return;
        CommitConfig(ReadContextFields(), "OBF: 应用 UI 绑定预览", applyPreview: true);
        if (!_preview) _resultLabel.Text = "已结束预览。请保存场景以保留修改。";
    }

    private void OnCancelPreviewPressed()
    {
        if (!_preview) return;
        _selectedIndex = -1;
        LoadConfigFromWindowRoot();
        RefreshDiagnostics();
        RefreshUi();
        _resultLabel.Text = "已取消预览。";
    }

    private void OnRefreshPressed()
    {
        if (_sceneRoot != null && !GodotObject.IsInstanceValid(_sceneRoot))
            LoadSceneContext(EditorInterface.Singleton.GetEditedSceneRoot());
        else if (_windowRoot != null && !GodotObject.IsInstanceValid(_windowRoot))
            LoadSceneContext(EditorInterface.Singleton.GetEditedSceneRoot());
        else
        {
            _sceneFilePath = _sceneRoot?.SceneFilePath ?? string.Empty;
            RunDesigner(ReadContextFields(), write: false);
            RefreshUi();
            _resultLabel.Text = "已刷新场景节点与校验状态。";
        }
    }

    private void OnAddTargetPressed()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
        {
            _resultLabel.Text = "请先在列表中选中一条已有绑定，再为其添加新的 Target。";
            return;
        }
        var source = _config.Bindings[_selectedIndex];
        if (source.Kind == GodotDesignerBindingKind.Component)
        {
            _resultLabel.Text = "子组件引用不支持额外 Target。";
            return;
        }
        var next = GodotDesignerMetadataCodec.Clone(_config);
        var usedTargets = new HashSet<string>(
            next.Bindings.Where(b => b.NodePath == source.NodePath).Select(b => b.EffectiveTargetKey()),
            StringComparer.Ordinal);
        if (next.Bindings.Any(b => b.NodePath == source.NodePath && b.Kind == GodotDesignerBindingKind.Command) &&
            GodotDesignerControlCatalog.TryGet(source.ControlType, out var cmdSpec) && cmdSpec.InteractableTarget != null)
            usedTargets.Add(cmdSpec.InteractableTarget);
        var suggested = GodotDesignerControlCatalog.CommonTargets.FirstOrDefault(t => !usedTargets.Contains(t)) ?? "Visible";
        var targetType = GodotDesignerControlCatalog.TryGetKnownTargetType(source.ControlType, suggested, out var known) ? known : "string";
        next.Bindings.Add(new GodotDesignerBindingEntry
        {
            NodePath = source.NodePath,
            ControlType = source.ControlType,
            FieldName = source.FieldName,
            Kind = GodotDesignerBindingKind.Data,
            Target = suggested,
            MemberName = EditorNaming.DefaultViewMemberName(source.NodePath.Split('/').Last()) + suggested,
            DataType = targetType,
            Mode = GodotDesignerBindMode.OneWay,
        });
        _selectedIndex = next.Bindings.Count - 1;
        ShowPreview(next);
        _resultLabel.Text = $"已为 '{source.NodePath}' 添加目标 '{suggested}' 预览，请确认属性名后应用。";
    }

    private GodotDesignerGenerationResult RunDesigner(GodotDesignerConfig config, bool write)
    {
        var result = GodotDesignerWorkspace.Run(ProjectSettings.GlobalizePath("res://"), config,
            _sceneFilePath, CollectSceneNodeSnapshot(config), write);
        _diagnostics = new List<GodotDesignerDiagnostic>(result.Diagnostics);
        _viewMembers = result.Members;
        _viewMethods = result.ViewMethods;
        _windowMethods = result.WindowMethods;
        _notifyPropertySources = result.NotifyPropertySources;
        _indexedView = config.Namespace + "." + config.ViewName;
        return result;
    }

    private void OnValidatePressed()
    {
        RunDesigner(ReadContextFields(), write: false);
        RefreshUi();
        var errors = _diagnostics.Count(d => d.IsError);
        var warnings = _diagnostics.Count(d => d.Severity == GodotDesignerSeverity.Warning);
        _resultLabel.Text = errors == 0
            ? $"校验通过（警告 {warnings} 项）。"
            : $"校验发现 {errors} 个错误、{warnings} 个警告，请查看下方列表。";
    }

    private void OnGeneratePressed()
    {
        if (_preview) return;
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
        {
            _resultLabel.Text = "请先打开场景并选择窗口根节点。";
            return;
        }
        if (string.IsNullOrEmpty(_sceneFilePath))
        {
            _resultLabel.Text = "请先保存当前场景（Ctrl+S），再执行代码生成。";
            return;
        }

        var config = ReadContextFields();
        var result = RunDesigner(config, write: true);
        RefreshUi();

        if (!result.Success)
        {
            _resultLabel.Text = $"生成中止：发现 {result.Diagnostics.Count(d => d.IsError)} 个错误，未写入任何文件。";
            return;
        }

        CommitConfig(config, "OBF: 更新 UI Designer 上下文配置");
        _diagnostics = new List<GodotDesignerDiagnostic>(result.Diagnostics);
        RefreshUi();
        UISetupPaths.TryNormalizeModuleRelative(config.ScriptDirectory, "脚本输出目录", out var scriptDir, out _);
        var windowName = config.WindowName;
        var written = result.Files.Where(f => f.IsModified).Select(f => f.RelativePath).ToList();
        var kept = result.Files.Count - written.Count;
        if (written.Count > 0)
            EditorInterface.Singleton.GetResourceFilesystem().Scan();

        var windowScriptRes = $"res://{scriptDir}/{windowName}.cs";
        var scriptHint = _windowRoot.GetScript().Obj == null && File.Exists(ProjectSettings.GlobalizePath(windowScriptRes))
            ? " 下一步：编译项目后点击「附加脚本」并保存场景。"
            : string.Empty;

        _resultLabel.Text = written.Count > 0
            ? $"生成完成：写入 {written.Count} 个文件（{string.Join(", ", written.Select(Path.GetFileName))}），保留未改 {kept} 个。{scriptHint}"
            : $"无变更：{kept} 个文件均已是最新（手写文件已受保护）。{scriptHint}";
        UpdateWindowActionStates();
    }

    private void OnAttachScriptPressed()
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return;
        if (!UISetupPaths.TryNormalizeModuleRelative(_config.ScriptDirectory, "脚本输出目录", out var scriptDir, out _))
            return;
        var resPath = $"res://{scriptDir}/{_config.WindowName.Trim()}.cs";
        if (!ResourceLoader.Exists(resPath))
        {
            _resultLabel.Text = $"找不到脚本 '{resPath}'，请先生成代码并编译项目。";
            return;
        }

        var script = ResourceLoader.Load<Script>(resPath);
        if (script == null)
        {
            _resultLabel.Text = $"无法加载脚本 '{resPath}'，请确认已成功编译 Godot .NET 项目。";
            return;
        }

        var undo = _plugin?.GetUndoRedo();
        if (undo != null)
        {
            var previous = _windowRoot.GetScript();
            undo.CreateAction("OBF: 附加 UIWindow 脚本", UndoRedo.MergeMode.Disable, _windowRoot);
            undo.AddDoMethod(_windowRoot, Node.MethodName.SetScript, script);
            undo.AddUndoMethod(_windowRoot, Node.MethodName.SetScript, previous);
            undo.CommitAction();
        }
        else
        {
            _windowRoot.SetScript(script);
        }
        EditorInterface.Singleton.MarkSceneAsUnsaved();
        _resultLabel.Text = $"已附加脚本 '{resPath}' 到 '{_windowRoot.Name}'，请保存场景（Ctrl+S）。";
        UpdateWindowActionStates();
    }

    private void OnBindingTreeItemSelected()
    {
        if (_updatingUi)
            return;
        var selected = _bindingTree.GetSelected();
        if (selected == null)
        {
            _selectedIndex = -1;
            RefreshEntryEditor();
            return;
        }
        _selectedIndex = (int)selected.GetMetadata(0).AsInt64();
        RefreshEntryEditor();
    }

    private void OnEventCommandItemSelected(long index)
    {
        if (index < 0 || _eventCommandList.GetItemMetadata((int)index).VariantType != Variant.Type.Int)
            return;
        var bindingIndex = (int)_eventCommandList.GetItemMetadata((int)index).AsInt64();
        if (bindingIndex >= 0 && bindingIndex < _config.Bindings.Count)
        {
            _selectedIndex = bindingIndex;
            _tabs.CurrentTab = 0;
            RefreshUi();
        }
    }

    private void OnDiagnosticSelected(long index)
    {
        if (index < 0 || index >= _diagnostics.Count)
            return;
        var diag = _diagnostics[(int)index];
        var contextControl = diag.Target switch
        {
            "Namespace" => _namespaceEdit,
            "ViewName" => _viewNameEdit,
            "WindowName" => _windowNameEdit,
            "ContractName" => _contractNameEdit,
            "ArchitectureType" => _architectureEdit,
            "ScriptDirectory" => _scriptDirEdit,
            _ => null,
        };
        if (contextControl != null)
        {
            _toggleContextButton.ButtonPressed = true;
            _contextPanel.Visible = true;
            contextControl.GrabFocus();
            _resultLabel.Text = diag.ToString();
            return;
        }
        if (diag.Target == "Level")
        {
            _toggleContextButton.ButtonPressed = true;
            _contextPanel.Visible = true;
            _levelOption.GrabFocus();
            _resultLabel.Text = diag.ToString();
            return;
        }
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return;

        var targetIndex = diag.BindingIndex >= 0 && diag.BindingIndex < _config.Bindings.Count
            ? diag.BindingIndex
            : -1;
        var nodePath = !string.IsNullOrEmpty(diag.NodePath) ? diag.NodePath : diag.Target;
        if (targetIndex < 0 && !string.IsNullOrEmpty(nodePath))
            targetIndex = _config.Bindings.FindIndex(b => b.NodePath == nodePath);
        if (targetIndex >= 0)
        {
            _selectedIndex = targetIndex;
            _tabs.CurrentTab = 0;
            RefreshUi();
            nodePath = _config.Bindings[targetIndex].NodePath;
        }
        if (!string.IsNullOrEmpty(nodePath))
        {
            var node = _windowRoot.GetNodeOrNull(nodePath);
            if (node != null && _selection != null)
            {
                _selection.Clear();
                _selection.AddNode(node);
            }
        }
        _resultLabel.Text = diag.ToString();
    }

    private void OnLocateEntryNodePressed()
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot) ||
            _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count || _selection == null)
            return;
        var node = _windowRoot.GetNodeOrNull(_config.Bindings[_selectedIndex].NodePath);
        if (node == null)
        {
            _resultLabel.Text = $"找不到节点 '{_config.Bindings[_selectedIndex].NodePath}'。";
            return;
        }
        _selection.Clear();
        _selection.AddNode(node);
    }

    private void OnReplaceEntryNodePressed()
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot) ||
            _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count || _selection == null)
            return;
        var node = _selection.GetSelectedNodes().OfType<Node>().FirstOrDefault(n =>
            GodotObject.IsInstanceValid(n) && n != _windowRoot && _windowRoot.IsAncestorOf(n));
        if (node == null)
        {
            _resultLabel.Text = "请在 SceneTree 中选中一个窗口子节点后再点击替换。";
            return;
        }
        var controlType = ObFramework.GodotEditor.GodotUiControlResolver.ResolveBindableControlType(node);
        if (controlType == null)
        {
            _resultLabel.Text = $"节点 '{node.Name}' 的类型 ({node.GetClass()}) 不受支持。";
            return;
        }
        var next = GodotDesignerMetadataCodec.Clone(_config);
        var entry = next.Bindings[_selectedIndex];
        entry.NodePath = _windowRoot.GetPathTo(node).ToString();
        entry.ControlType = controlType;
        if (controlType == "AUIComponent" || entry.Kind == GodotDesignerBindingKind.Component)
            next.Bindings[_selectedIndex] = GodotDesignerControlCatalog.CreateDefaultEntry(entry.NodePath, node.Name.ToString(), controlType);
        else if (GodotDesignerControlCatalog.TryGet(controlType, out var spec))
        {
            if (spec.SupportsCommand && !spec.SupportsData)
                entry.Kind = GodotDesignerBindingKind.Command;
            else if (!spec.SupportsCommand)
                entry.Kind = GodotDesignerBindingKind.Data;
            if (!spec.SupportsTwoWay)
                entry.Mode = GodotDesignerBindMode.OneWay;
        }
        CommitConfig(next, "OBF: 替换绑定节点引用");
    }

    private void OnEntryKindChanged()
    {
        if (_updatingUi || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        CommitSelectedEntryEdit("OBF: 修改绑定种类");
    }

    private void OnExistingMemberPicked(long index)
    {
        if (_updatingUi || index <= 0 || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        var member = _existingMemberOption.GetItemText((int)index);
        if (string.IsNullOrEmpty(member))
            return;
        var next = GodotDesignerMetadataCodec.Clone(_config);
        var entry = next.Bindings[_selectedIndex];
        entry.MemberName = member;
        if (entry.Kind == GodotDesignerBindingKind.Data)
        {
            if (_viewMembers.TryGetValue(member, out var declaration))
                entry.DataType = declaration.Type;
            else
                entry.DataType = _config.Bindings.First(b => b.Kind == entry.Kind && b.MemberName.Trim() == member).DataType;
        }
        else if (entry.Kind == GodotDesignerBindingKind.Command && _viewMembers.TryGetValue(member, out var cmdDecl))
        {
            entry.CommandParameterType = cmdDecl.ParameterType;
            entry.IsAsync = cmdDecl.IsAsync;
            entry.CanExecute = cmdDecl.CanExecute;
            entry.AllowConcurrentExecutions = cmdDecl.AllowConcurrentExecutions;
            entry.CancelOnClose = cmdDecl.CancelOnClose;
        }
        CommitConfig(next, "OBF: 复用已有 View 成员");
    }

    private void OnTargetPresetPicked(long index)
    {
        if (_updatingUi || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        _entryTargetEdit.Text = index <= 0 ? string.Empty : _entryTargetPresetOption.GetItemText((int)index);
        CommitSelectedEntryEdit("OBF: 修改目标属性");
    }

    private void OnDataTypePresetPicked(long index)
    {
        if (_updatingUi || index <= 0 || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        _entryDataTypeEdit.Text = _entryDataTypeOption.GetItemText((int)index);
        CommitSelectedEntryEdit("OBF: 修改绑定数据类型");
    }

    private void OnLocalConverterPicked(long index)
    {
        if (_updatingUi || index <= 0 || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        _entryConverterEdit.Text = _localConverterOption.GetItemText((int)index);
        _entryConverterTypeEdit.Text = string.Empty;
        CommitSelectedEntryEdit("OBF: 选择本地转换方法");
    }

    private void OnCanExecutePicked(long index)
    {
        if (_updatingUi || index <= 0 || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        _entryCanExecuteEdit.Text = _canExecuteOption.GetItemText((int)index);
        CommitSelectedEntryEdit("OBF: 选择 CanExecute 方法");
    }

    private void CommitSelectedEntryEdit(string actionName)
    {
        if (_updatingUi || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        var next = GodotDesignerMetadataCodec.Clone(_config);
        var entry = next.Bindings[_selectedIndex];
        entry.FieldName = _entryFieldEdit.Text.Trim();
        entry.Kind = (GodotDesignerBindingKind)_entryKindOption.GetSelectedId();
        entry.MemberName = _entryMemberEdit.Text.Trim();
        var targetText = _entryTargetEdit.Text.Trim();
        entry.Target = targetText.Length == 0 ? null : targetText;
        var dataType = _entryDataTypeEdit.Text.Trim();
        entry.DataType = dataType.Length == 0 ? "string" : dataType;
        entry.Mode = (GodotDesignerBindMode)_entryModeOption.GetSelectedId();
        entry.Format = string.IsNullOrEmpty(_entryFormatEdit.Text) ? null : _entryFormatEdit.Text;
        entry.Invert = _entryInvertCheck.ButtonPressed;
        entry.TrueValue = ReadConstant(_entryTrueKindOption, _entryTrueValueEdit);
        entry.FalseValue = ReadConstant(_entryFalseKindOption, _entryFalseValueEdit);
        entry.DefaultValue = ReadConstant(_entryDefaultKindOption, _entryDefaultValueEdit);
        entry.Map = ParseMapText(_entryMapEdit.Text, out var mapError);
        if (mapError != null)
        {
            _resultLabel.Text = mapError;
            return;
        }
        entry.Converter = GodotDesignerControlCatalog.EmptyToNull(_entryConverterEdit.Text);
        entry.ConvertBack = GodotDesignerControlCatalog.EmptyToNull(_entryConvertBackEdit.Text);
        entry.ConverterType = GodotDesignerControlCatalog.EmptyToNull(_entryConverterTypeEdit.Text);
        entry.IsAsync = _entryAsyncCheck.ButtonPressed;
        entry.AllowConcurrentExecutions = _entryAllowConcurrentCheck.ButtonPressed;
        entry.CancelOnClose = _entryCancelOnCloseCheck.ButtonPressed;
        entry.CommandParameterType = GodotDesignerControlCatalog.EmptyToNull(_entryCommandParamEdit.Text);
        entry.CanExecute = GodotDesignerControlCatalog.EmptyToNull(_entryCanExecuteEdit.Text);
        var deps = _entryCanExecuteDepsEdit.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        entry.CanExecuteDependsOn = deps.Count == 0 ? null : deps;

        CommitConfig(next, actionName);
    }

    private static GodotDesignerConstant? ReadConstant(OptionButton kindOption, LineEdit valueEdit)
    {
        switch (kindOption.GetSelectedId())
        {
            case 1: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = valueEdit.Text };
            case 2: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Bool, Value = valueEdit.Text.Trim() };
            case 3: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Int, Value = valueEdit.Text.Trim() };
            case 4: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Long, Value = valueEdit.Text.Trim() };
            case 5: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Float, Value = valueEdit.Text.Trim() };
            case 6: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Double, Value = valueEdit.Text.Trim() };
            case 7: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Char, Value = valueEdit.Text };
            case 8: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Null, Value = string.Empty };
            case 9:
            {
                var raw = valueEdit.Text.Trim();
                var dot = raw.LastIndexOf('.');
                return dot > 0 && dot < raw.Length - 1
                    ? new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, EnumType = raw.Substring(0, dot).Trim(), Value = raw.Substring(dot + 1).Trim() }
                    : new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Enum, Value = raw };
            }
            case 10: return new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Type, Value = valueEdit.Text.Trim() };
            default: return null;
        }
    }

    private static void WriteConstant(OptionButton kindOption, LineEdit valueEdit, GodotDesignerConstant? value)
    {
        if (value == null)
        {
            kindOption.Select(0);
            valueEdit.Text = string.Empty;
            return;
        }
        var id = value.Kind switch
        {
            GodotDesignerConstantKind.String => 1,
            GodotDesignerConstantKind.Bool => 2,
            GodotDesignerConstantKind.Int => 3,
            GodotDesignerConstantKind.Long => 4,
            GodotDesignerConstantKind.Float => 5,
            GodotDesignerConstantKind.Double => 6,
            GodotDesignerConstantKind.Char => 7,
            GodotDesignerConstantKind.Null => 8,
            GodotDesignerConstantKind.Enum => 9,
            GodotDesignerConstantKind.Type => 10,
            _ => 0,
        };
        kindOption.Select(id);
        valueEdit.Text = value.Kind == GodotDesignerConstantKind.Enum && !string.IsNullOrEmpty(value.EnumType)
            ? value.EnumType + "." + value.Value
            : value.Value;
    }

    private static string FormatMapText(List<GodotDesignerMapEntry>? map) => GodotDesignerMapTextCodec.Format(map);

    private static List<GodotDesignerMapEntry>? ParseMapText(string text, out string? error) => GodotDesignerMapTextCodec.Parse(text, out error);

    private void OnRemoveBindingPressed()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            return;
        var next = GodotDesignerMetadataCodec.Clone(_config);
        next.Bindings.RemoveAt(_selectedIndex);
        _selectedIndex = Math.Min(_selectedIndex, next.Bindings.Count - 1);
        CommitConfig(next, "OBF: 删除 UI 控件绑定");
    }

    private void CommitConfig(GodotDesignerConfig next, string actionName, bool persistDefaults = false, bool applyPreview = false)
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return;

        if (!persistDefaults && !applyPreview &&
            GodotDesignerMetadataCodec.Serialize(next) == GodotDesignerMetadataCodec.Serialize(_config))
            return;
        if (_preview && !applyPreview)
        {
            ShowPreview(next);
            return;
        }
        if (!RunDesigner(next, write: false).Success)
        {
            _preview = true;
            _config = next;
            RefreshUi();
            _resultLabel.Text = "配置存在冲突，未写入。请修复后应用或取消预览。";
            return;
        }
        _preview = false;
        var before = _windowRoot.HasMeta(GodotDesignerMetadataCodec.MetadataKey)
            ? _windowRoot.GetMeta(GodotDesignerMetadataCodec.MetadataKey).AsString()
            : string.Empty;
        var after = GodotDesignerMetadataCodec.Serialize(next);
        if (after == before || (applyPreview && before.Length == 0 && next.Bindings.Count == 0))
        {
            LoadConfigFromWindowRoot();
            RefreshUi();
            return;
        }

        var undo = _plugin?.GetUndoRedo();
        if (undo != null)
        {
            undo.CreateAction(actionName, UndoRedo.MergeMode.Disable, _windowRoot);
            undo.AddDoMethod(this, MethodName.ApplyMetadata, _windowRoot, after);
            undo.AddUndoMethod(this, MethodName.ApplyMetadata, _windowRoot, before);
            undo.CommitAction();
        }
        else
        {
            ApplyMetadata(_windowRoot, after);
        }
    }

    private void ApplyMetadata(Node target, string json)
    {
        if (!GodotObject.IsInstanceValid(target))
            return;
        if (string.IsNullOrEmpty(json))
        {
            if (target.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
                target.RemoveMeta(GodotDesignerMetadataCodec.MetadataKey);
        }
        else
        {
            target.SetMeta(GodotDesignerMetadataCodec.MetadataKey, json);
        }

        if (ReferenceEquals(target, _windowRoot))
        {
            LoadConfigFromWindowRoot();
            RefreshDiagnostics();
            RefreshUi();
        }
        EditorInterface.Singleton.MarkSceneAsUnsaved();
    }

    private Dictionary<string, GodotDesignerSceneNodeInfo> CollectSceneNodeSnapshot(GodotDesignerConfig config) =>
        ObFramework.GodotEditor.GodotUiControlResolver.CollectSnapshot(_windowRoot, config);

    private void RefreshDiagnostics()
    {
        if (_windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
        {
            _diagnostics = new List<GodotDesignerDiagnostic>();
            return;
        }
        _diagnostics = GodotDesignerValidator.Validate(_config, CollectSceneNodeSnapshot(_config));
    }

    private void RefreshUi()
    {
        _updatingUi = true;
        try
        {
            var hasWindow = _windowRoot != null && GodotObject.IsInstanceValid(_windowRoot);
            _scenePathLabel.Text = _sceneRoot == null
                ? "(无场景)"
                : string.IsNullOrEmpty(_sceneFilePath)
                    ? $"{_sceneRoot.Name} (未保存)"
                    : _sceneFilePath;

            _windowSelector.Clear();
            var selectedWindowIndex = -1;
            for (var i = 0; i < _windowCandidates.Count; i++)
            {
                var node = _windowCandidates[i];
                if (!GodotObject.IsInstanceValid(node))
                    continue;
                var label = node == _sceneRoot ? $"{node.Name} (Root)" : _sceneRoot?.GetPathTo(node).ToString() ?? node.Name.ToString();
                _windowSelector.AddItem(label, i);
                if (ReferenceEquals(node, _windowRoot))
                    selectedWindowIndex = _windowSelector.ItemCount - 1;
            }
            if (selectedWindowIndex >= 0)
                _windowSelector.Select(selectedWindowIndex);

            _viewNameEdit.Text = _config.ViewName;
            _windowNameEdit.Text = _config.WindowName;
            _namespaceEdit.Text = _config.Namespace;
            _contractNameEdit.Text = _config.ContractName;
            _architectureEdit.Text = _config.ArchitectureType;
            var levelIndex = Array.FindIndex(Levels, l => string.Equals(l, _config.Level, StringComparison.OrdinalIgnoreCase));
            _levelOption.Select(levelIndex >= 0 ? levelIndex : 1);
            _scriptDirEdit.Text = _config.ScriptDirectory;

            _viewNameEdit.Editable = hasWindow;
            _windowNameEdit.Editable = hasWindow;
            _namespaceEdit.Editable = hasWindow;
            _contractNameEdit.Editable = hasWindow;
            _architectureEdit.Editable = hasWindow;
            _component.ButtonPressed = _config.IsComponent;
            _component.Disabled = !hasWindow;
            _levelOption.Disabled = !hasWindow || _config.IsComponent;
            _applyPreview.Visible = _cancelPreview.Visible = _preview;
            _removeBindingButton.Text = _preview ? "从预览中移除" : "删除当前绑定";
            _scriptDirEdit.Editable = hasWindow;
            _saveConfigButton.Disabled = !hasWindow || _preview;
            _validateButton.Disabled = !hasWindow;
            _generateButton.Disabled = !hasWindow || _preview;
            _addSelectedButton.Disabled = !hasWindow;
            _addTargetButton.Disabled = !hasWindow || _selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count;
            _refreshButton.Disabled = _sceneRoot == null;

            RefreshBindingTree();
            RefreshEntryEditor();
            RefreshEventTab();
            RefreshDiagnosticsUi();
            UpdateWindowActionStates();
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void RefreshBindingTree()
    {
        _bindingTree.Clear();
        var root = _bindingTree.CreateItem();
        var counts = _config.Bindings.GroupBy(GodotDesignerBatch.ReferenceKey)
            .ToDictionary(g => g.Key, g => g.Count());
        var diagByIndex = _diagnostics
            .Where(d => d.BindingIndex >= 0)
            .GroupBy(d => d.BindingIndex)
            .ToDictionary(g => g.Key, g => g.ToList());
        var diagByNode = _diagnostics
            .Where(d => d.BindingIndex < 0 && !string.IsNullOrEmpty(d.NodePath))
            .GroupBy(d => d.NodePath, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        for (var i = 0; i < _config.Bindings.Count; i++)
        {
            var entry = _config.Bindings[i];
            var item = _bindingTree.CreateItem(root);
            item.SetMetadata(0, i);
            item.SetText(0, entry.NodePath);
            item.SetText(1, entry.ControlType);
            var child = entry.Kind == GodotDesignerBindingKind.Component;
            var isCmd = entry.Kind == GodotDesignerBindingKind.Command;
            var references = counts[GodotDesignerBatch.ReferenceKey(entry)];
            var member = child ? entry.FieldName : entry.MemberName;
            var targetLabel = child ? "组件" : isCmd ? "Command" : (entry.HasExplicitTarget ? entry.Target! : "(默认)");
            item.SetText(2, targetLabel);
            item.SetText(3, $"{member} ×{references}");
            var typeLabel = child ? "子组件" : isCmd ? (entry.IsAsync ? "async cmd" : "cmd") : entry.DataType;
            if (!child && !isCmd && _viewMembers.TryGetValue(entry.MemberName.Trim(), out var info))
            {
                typeLabel += info.Observability switch
                {
                    ViewDeclarations.ObservabilityKind.BindableProperty => " [Bindable]",
                    ViewDeclarations.ObservabilityKind.ComputedObservable => " [计算]",
                    ViewDeclarations.ObservabilityKind.Unobservable => " [普通!]",
                    _ => string.Empty,
                };
            }
            item.SetText(4, typeLabel);
            item.SetText(5, child ? "引用" : isCmd ? "Event" : entry.Mode.ToString());
            for (var col = 0; col < 6; col++)
                item.SetTooltipText(col, item.GetText(col));

            var status = "OK";
            var color = GetEditorColor("success_color", new Color(0.45f, 0.85f, 0.45f));
            var diags = new List<GodotDesignerDiagnostic>();
            if (diagByIndex.TryGetValue(i, out var rowDiags)) diags.AddRange(rowDiags);
            if (diagByNode.TryGetValue(entry.NodePath, out var nodeDiags)) diags.AddRange(nodeDiags);
            if (diags.Count > 0)
            {
                if (diags.Any(d => d.IsError))
                {
                    status = "错误";
                    color = GetEditorColor("error_color", new Color(1f, 0.45f, 0.45f));
                }
                else if (diags.Any(d => d.Severity == GodotDesignerSeverity.Warning))
                {
                    status = "警告";
                    color = GetEditorColor("warning_color", new Color(1f, 0.85f, 0.4f));
                }
            }
            item.SetText(6, status);
            item.SetCustomColor(6, color);

            if (i == _selectedIndex)
                item.Select(0);
        }

        _countLabel.Text = (_preview ? "预览（未写入）" : "已绑定控件") + $"：{_config.Bindings.Count}";
    }

    private void RefreshEntryEditor()
    {
        var prevUpdating = _updatingUi;
        _updatingUi = true;
        try
        {
            if (_selectedIndex < 0 || _selectedIndex >= _config.Bindings.Count)
            {
                _editorEmptyLabel.Visible = true;
                _editorPanel.Visible = false;
                return;
            }

            var entry = _config.Bindings[_selectedIndex];
            _editorEmptyLabel.Visible = false;
            _editorPanel.Visible = true;

            var exists = _windowRoot != null && GodotObject.IsInstanceValid(_windowRoot) && _windowRoot.GetNodeOrNull(entry.NodePath) != null;
            _entryNodeLabel.Text = exists ? entry.NodePath : $"{entry.NodePath} (缺失)";
            _entryControlTypeLabel.Text = entry.ControlType;
            _entryFieldEdit.Text = entry.FieldName;
            _entryMemberEdit.Text = entry.MemberName;
            _entryTargetEdit.Text = entry.Target ?? string.Empty;
            var presetTargetIdx = entry.HasExplicitTarget ? Array.IndexOf(GodotDesignerControlCatalog.CommonTargets, entry.Target) + 1 : 0;
            _entryTargetPresetOption.Select(presetTargetIdx >= 0 ? presetTargetIdx : 0);

            var hasSpec = GodotDesignerControlCatalog.TryGet(entry.ControlType, out var spec);
            var child = entry.Kind == GodotDesignerBindingKind.Component;
            var isData = entry.Kind == GodotDesignerBindingKind.Data;
            var isCmd = entry.Kind == GodotDesignerBindingKind.Command;
            _entryKindOption.SetItemDisabled(0, false);
            _entryKindOption.SetItemDisabled(1, !hasSpec || !spec.SupportsCommand);
            _entryKindOption.SetItemDisabled(2, !child);
            _entryKindOption.Select((int)entry.Kind);
            _entryMemberEdit.Editable = !child;
            _entryTargetEdit.Editable = isData;
            _entryTargetPresetOption.Disabled = !isData;

            _existingMemberOption.Clear();
            if (_indexedView != _config.Namespace + "." + _config.ViewName)
            {
                _viewMembers.Clear();
                _viewMethods.Clear();
                _windowMethods.Clear();
                _notifyPropertySources.Clear();
            }
            _existingMemberOption.AddItem("(校验或刷新后复用已有成员)");
            var candidates = _viewMembers.Where(pair => isCmd
                ? pair.Value.Command
                : !pair.Value.Command && (entry.Mode != GodotDesignerBindMode.TwoWay || pair.Value.Writable))
                .Select(pair => pair.Key);
            foreach (var name in _config.Bindings
                .Where(b => b.Kind == entry.Kind && !string.IsNullOrWhiteSpace(b.MemberName))
                .Select(b => b.MemberName.Trim()).Concat(candidates).Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal))
                _existingMemberOption.AddItem(name);
            _existingMemberOption.Disabled = child || _existingMemberOption.ItemCount <= 1;

            _entryDataTypeEdit.Text = entry.DataType;
            _entryDataTypeEdit.Editable = isData;
            var typePreset = Array.IndexOf(DataTypes, entry.DataType);
            _entryDataTypeOption.Select(entry.DataType == "bool?" ? DataTypes.Length + 1 : typePreset >= 0 ? typePreset + 1 : 0);
            _entryDataTypeOption.Disabled = !isData;

            _entryModeOption.Select(entry.Mode == GodotDesignerBindMode.TwoWay ? 1 : 0);
            var canTwoWay = isData && hasSpec && spec.SupportsTwoWay &&
                (!entry.HasExplicitTarget || string.Equals(entry.Target!.Trim(), spec.DefaultTarget, StringComparison.Ordinal));
            _entryModeOption.SetItemDisabled(1, !canTwoWay);
            _entryModeOption.Disabled = !isData;

            _refreshHintLabel.Visible = false;
            if (isData && _viewMembers.TryGetValue(entry.MemberName.Trim(), out var memberInfo) &&
                memberInfo.Observability == ViewDeclarations.ObservabilityKind.Unobservable)
            {
                _refreshHintLabel.Visible = true;
                _refreshHintLabel.Text = GodotDesignerControlCatalog.FormatUnobservableHint(entry.MemberName.Trim(), _notifyPropertySources);
                _refreshHintLabel.AddThemeColorOverride("font_color", GetEditorColor("warning_color", new Color(1f, 0.85f, 0.4f)));
            }

            _transformPanel.Visible = isData;
            _entryFormatEdit.Text = entry.Format ?? string.Empty;
            _entryInvertCheck.ButtonPressed = entry.Invert;
            WriteConstant(_entryTrueKindOption, _entryTrueValueEdit, entry.TrueValue);
            WriteConstant(_entryFalseKindOption, _entryFalseValueEdit, entry.FalseValue);
            WriteConstant(_entryDefaultKindOption, _entryDefaultValueEdit, entry.DefaultValue);
            _entryMapEdit.Text = FormatMapText(entry.Map);
            _entryConverterEdit.Text = entry.Converter ?? string.Empty;
            _entryConvertBackEdit.Text = entry.ConvertBack ?? string.Empty;
            _entryConverterTypeEdit.Text = entry.ConverterType ?? string.Empty;

            _localConverterOption.Clear();
            _localConverterOption.AddItem("(选择窗口方法)");
            foreach (var pair in _windowMethods.Where(p => p.Value.Any(s => GodotDesignerControlCatalog.IsUsableConverterMethod(s, requireStatic: false)))
                         .OrderBy(p => p.Key, StringComparer.Ordinal))
                _localConverterOption.AddItem(pair.Key);
            _localConverterOption.Disabled = !isData || _localConverterOption.ItemCount <= 1;

            _commandPanel.Visible = isCmd;
            _entryAsyncCheck.ButtonPressed = entry.IsAsync;
            _entryAllowConcurrentCheck.ButtonPressed = entry.AllowConcurrentExecutions;
            _entryCancelOnCloseCheck.ButtonPressed = entry.CancelOnClose;
            _entryCommandParamEdit.Text = entry.CommandParameterType ?? string.Empty;
            _entryCommandParamEdit.Editable = isCmd && hasSpec && GodotDesignerControlCatalog.SupportsCommandEventValue(spec);
            _entryCanExecuteEdit.Text = entry.CanExecute ?? string.Empty;
            _entryCanExecuteDepsEdit.Text = entry.CanExecuteDependsOn != null ? string.Join(", ", entry.CanExecuteDependsOn) : string.Empty;

            _canExecuteOption.Clear();
            _canExecuteOption.AddItem("(选择 View bool 方法)");
            foreach (var pair in _viewMethods.Where(p => p.Value.Any(GodotDesignerControlCatalog.IsUsableCanExecuteMethod))
                         .OrderBy(p => p.Key, StringComparer.Ordinal))
                _canExecuteOption.AddItem(pair.Key);
            _canExecuteOption.Disabled = !isCmd || _canExecuteOption.ItemCount <= 1;
        }
        finally
        {
            _updatingUi = prevUpdating;
        }
    }

    private void RefreshEventTab()
    {
        _eventCommandList.Clear();
        for (var i = 0; i < _config.Bindings.Count; i++)
        {
            var entry = _config.Bindings[i];
            if (entry.Kind == GodotDesignerBindingKind.Data) continue;
            var target = entry.Kind == GodotDesignerBindingKind.Component ? entry.FieldName : entry.MemberName;
            var idx = _eventCommandList.AddItem($"{entry.NodePath} ({entry.ControlType}) → {target}");
            _eventCommandList.SetItemMetadata(idx, i);
        }
        if (_eventCommandList.ItemCount == 0)
            _eventCommandList.AddItem("（当前无命令或子组件引用）");
    }

    private void RefreshDiagnosticsUi()
    {
        _diagnosticList.Clear();
        var errors = 0;
        var warnings = 0;
        foreach (var diag in _diagnostics)
        {
            var idx = _diagnosticList.AddItem(diag.ToString());
            if (diag.IsError)
            {
                errors++;
                _diagnosticList.SetItemCustomFgColor(idx, GetEditorColor("error_color", new Color(1f, 0.45f, 0.45f)));
            }
            else if (diag.Severity == GodotDesignerSeverity.Warning)
            {
                warnings++;
                _diagnosticList.SetItemCustomFgColor(idx, GetEditorColor("warning_color", new Color(1f, 0.85f, 0.4f)));
            }
        }

        if (_windowRoot == null)
        {
            _validationBadge.Text = "未选择窗口根节点";
            _validationBadge.RemoveThemeColorOverride("font_color");
        }
        else if (errors > 0)
        {
            _validationBadge.Text = $"校验失败: {errors} 个错误, {warnings} 个警告";
            _validationBadge.AddThemeColorOverride("font_color", GetEditorColor("error_color", new Color(1f, 0.45f, 0.45f)));
        }
        else if (warnings > 0)
        {
            _validationBadge.Text = $"校验通过 (警告 {warnings} 项)";
            _validationBadge.AddThemeColorOverride("font_color", GetEditorColor("warning_color", new Color(1f, 0.85f, 0.4f)));
        }
        else
        {
            _validationBadge.Text = "校验通过";
            _validationBadge.AddThemeColorOverride("font_color", GetEditorColor("success_color", new Color(0.45f, 0.85f, 0.45f)));
        }
    }

    private void UpdateWindowActionStates()
    {
        var canAttach = false;
        if (_windowRoot != null && GodotObject.IsInstanceValid(_windowRoot) &&
            !string.IsNullOrWhiteSpace(_config.WindowName) &&
            UISetupPaths.TryNormalizeModuleRelative(_config.ScriptDirectory, "脚本输出目录", out var scriptDir, out _))
        {
            var resPath = $"res://{scriptDir}/{_config.WindowName.Trim()}.cs";
            var currentScript = _windowRoot.GetScript().Obj as Script;
            canAttach = ResourceLoader.Exists(resPath) &&
                        !string.Equals(currentScript?.ResourcePath, resPath, StringComparison.OrdinalIgnoreCase);
        }
        _attachScriptButton.Disabled = !canAttach || _preview;
    }

    private List<Node> TryExtractDroppedNodes(Variant data)
    {
        var result = new List<Node>();
        if (data.VariantType != Variant.Type.Dictionary || _windowRoot == null || !GodotObject.IsInstanceValid(_windowRoot))
            return result;
        var dict = data.AsGodotDictionary();
        if (!dict.ContainsKey("type") || dict["type"].AsString() != "nodes" || !dict.ContainsKey("nodes"))
            return result;
        var treeRoot = GetTree()?.Root;
        if (treeRoot == null)
            return result;
        var paths = dict["nodes"].AsGodotArray();
        foreach (var raw in paths)
        {
            if (raw.VariantType != Variant.Type.NodePath)
                continue;
            var node = treeRoot.GetNodeOrNull(raw.AsNodePath());
            if (node != null && GodotObject.IsInstanceValid(node) && node != _windowRoot && _windowRoot.IsAncestorOf(node))
                result.Add(node);
        }
        return result;
    }

    private static string? ResolveSupportedControlType(Node node) =>
        ObFramework.GodotEditor.GodotUiControlResolver.ResolveSupportedControlType(node);

    private Color GetEditorColor(string name, Color fallback)
    {
        var theme = EditorInterface.Singleton.GetEditorTheme();
        return theme != null && theme.HasColor(name, "Editor")
            ? theme.GetColor(name, "Editor")
            : fallback;
    }

}
#endif
