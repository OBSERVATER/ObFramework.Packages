#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal sealed class GodotDesignerCommandPlan
    {
        public string MethodName = string.Empty;
        public string CommandName = string.Empty;
        public bool IsAsync;
        public string? ParameterType;
        public bool AllowConcurrentExecutions;
        public bool CancelOnClose = true;
        public string? CanExecute;
        public bool HasManualDeclaration;
    }

    internal sealed class GodotDesignerConverterStub
    {
        public string Name = string.Empty;
        public string ParameterType = string.Empty;
        public string ReturnOrOutType = string.Empty;
        public bool IsTryConvertBack;
    }

    // Keep the editable declarations and the owned output separate. A compatible manual
    // declaration can take over an old generated member without being emitted twice.
    internal sealed class GodotDesignerViewPlan
    {
        private readonly List<GodotDesignerDiagnostic> _diagnostics;
        private readonly ViewDeclarations _oldWindow;
        private readonly string _ns;
        private readonly string _viewName;
        private readonly string _windowName;
        private readonly GodotDesignerExistingSources _sources;
        public readonly ViewDeclarations View;
        public readonly ViewDeclarations Previous;
        public readonly ViewDeclarations Window;
        public readonly SortedDictionary<string, string> Properties = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, SortedSet<string>> PropertyCommandDeps = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, GodotDesignerCommandPlan> Commands = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, string> PreviousProperties = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, SortedSet<string>> PreviousPropertyDeps = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, GodotDesignerCommandPlan> PreviousCommands = new(StringComparer.Ordinal);
        public readonly List<GodotDesignerCommandPlan> NewAsyncCommands = new();
        public readonly SortedDictionary<string, string?> NewViewCanExecuteStubs = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, GodotDesignerConverterStub> NewWindowConverterStubs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, ViewDeclarations> ConverterTypes = new(StringComparer.Ordinal);
        public readonly Dictionary<int, string> ResolvedConverterTypes = new();
        public bool NeedsOnBindingParseError { get; private set; }
        public Func<string, ViewDeclarations?>? ResolveProjectType;

        public GodotDesignerViewPlan(string ns, string view, string window, string contract,
            GodotDesignerExistingSources sources, List<GodotDesignerDiagnostic> diagnostics)
        {
            _diagnostics = diagnostics;
            _ns = ns;
            _viewName = view;
            _windowName = window;
            _sources = sources;
            View = new ViewDeclarations(ns, view, contract);
            Previous = new ViewDeclarations(ns, view, contract);
            Window = new ViewDeclarations(ns, window);
            _oldWindow = new ViewDeclarations(ns, window);
            if (!View.Add(sources.ViewManualSource, Window) && sources.ViewManualSource != null)
                Error("OBFD210", $"原文件中没有找到 '{view}'，请检查 View 名称及命名空间。", view);
            if (!Window.Add(sources.WindowManualSource, View) && sources.WindowManualSource != null)
                Error("OBFD210", $"原文件中没有找到 '{window}'，请检查窗口名称及命名空间。", window);
            View.Add(sources.ContractManualSource, Window);
            foreach (var source in sources.AdditionalSources)
                View.Add(source, Window);
            Previous.Add(sources.ViewGeneratedSource);

            if (sources.WindowGeneratedSource is string old && !ValidateOldWindow(old, ns, view, contract, window))
                Error("OBFD210", $"'{window}.g.cs' 的来源、View 或接口已改变，请先检查重命名及共享引用。", window);

            foreach (var member in new[] { "GetArchitecture", "Level", "ResolveBoundControls", "OnWindowReady", "_Ready" })
                if (Window.Members.ContainsKey(member) && !(member == "_Ready" && Window.OverridesReady)
                    && !(member == "OnWindowReady" && Window.Hooks.Contains(member)))
                    Error("OBFD206", $"窗口生成成员 '{member}' 与手写声明冲突。", member);

            foreach (var index in new[] { View, Previous, Window, _oldWindow })
                if (index.Error != null) Error("OBFD210", index.Error, view);

            foreach (var pair in Previous.Members)
            {
                if (!pair.Value.Readable) continue;
                if (pair.Value.Command)
                {
                    var cmdPlan = new GodotDesignerCommandPlan
                    {
                        MethodName = pair.Value.SourceName,
                        CommandName = pair.Key,
                        IsAsync = pair.Value.IsAsync,
                        ParameterType = pair.Value.ParameterType,
                        AllowConcurrentExecutions = pair.Value.AllowConcurrentExecutions,
                        CancelOnClose = pair.Value.CancelOnClose,
                        CanExecute = pair.Value.CanExecute,
                    };
                    Commands[pair.Value.SourceName] = cmdPlan;
                    PreviousCommands[pair.Value.SourceName] = cmdPlan;
                }
                else
                {
                    Properties[pair.Key] = pair.Value.Type;
                    PreviousProperties[pair.Key] = pair.Value.Type;
                    if (pair.Value.NotifyCanExecuteChangedFor != null && pair.Value.NotifyCanExecuteChangedFor.Count > 0)
                    {
                        var deps = new SortedSet<string>(pair.Value.NotifyCanExecuteChangedFor, StringComparer.Ordinal);
                        PropertyCommandDeps[pair.Key] = new SortedSet<string>(deps, StringComparer.Ordinal);
                        PreviousPropertyDeps[pair.Key] = deps;
                    }
                }
            }
        }

        private bool ValidateOldWindow(string old, string ns, string view, string contract, string window)
        {
            if (!_oldWindow.Add(old) || !old.Replace("\r\n", "\n").StartsWith(
                    "// <auto-generated/>\n// Generated by OBF UI Designer for Godot. Do not edit manually.\n", StringComparison.Ordinal)
                || old.Substring(_oldWindow.BodyEnd + 1).Trim() != (ns.Length == 0 ? "" : "}")
                || !old.Contains($"BindViewAttribute(typeof({view}), typeof({contract}))"))
                return false;

            foreach (var pair in _oldWindow.BoundAttributes)
            {
                string? defaultTarget = null;
                if (_oldWindow.Members.TryGetValue(pair.Key, out var fieldMember))
                {
                    var shortType = fieldMember.Type.Split('.').Last();
                    if (GodotDesignerControlCatalog.TryGet(shortType, out var fieldSpec))
                        defaultTarget = fieldSpec.DefaultTarget;
                }
                var seenTargets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var attr in pair.Value)
                {
                    var key = attr.IsCommand ? "@command" : (attr.Target ?? defaultTarget ?? "@default");
                    if (!seenTargets.Add(key))
                        return false;
                }
            }

            return !_oldWindow.Members.Keys.Except(_oldWindow.Bindings.Keys).Except(_oldWindow.ComponentFields)
                .Except(new[] { "_Ready", "GetArchitecture", "Level", "ResolveBoundControls", "OnWindowReady" }).Any();
        }

        public void Merge(IReadOnlyList<GodotDesignerBindingEntry> entries, bool component)
        {
            var expected = component ? "AUIComponent" : "AUIWindow";
            if (Window.UiBase != null && Window.UiBase != expected || _oldWindow.UiBase != null && _oldWindow.UiBase != expected)
                Error("OBFD212", $"已有脚本的基类与 '{expected}' 不一致，请检查根节点类型或选择新的类名。", _windowName);

            var bound = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal) { _viewName };
            var targets = new Dictionary<string, (string Label, string NodePath, int Index)>(StringComparer.Ordinal);
            var checkedFields = new HashSet<string>(StringComparer.Ordinal);
            var commandRows = new Dictionary<string, GodotDesignerBindingEntry>(StringComparer.Ordinal);
            var ownedCommands = new HashSet<string>(_oldWindow.BoundAttributes.Values.SelectMany(list => list)
                .Where(a => a.IsCommand).Select(a => a.Source), StringComparer.Ordinal);
            // Another generated window may rely on the previous shared command policy.
            foreach (var source in _sources.AdditionalSources)
                ownedCommands.RemoveWhere(command => source.Contains($"UIBindCommandAttribute(nameof({_viewName}.{command}))"));
            var pendingCommandDeps = new List<(string CommandName, string DepName, string Label, string NodePath, int Index)>();
            var pendingCanExecutes = new List<(GodotDesignerBindingEntry Entry, string MethodName, string CommandName, string CanExecuteName, string? ParamType, int Index)>();

            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                var nodePath = entry.NodePath.Trim();
                var targetLabel = entry.HasExplicitTarget ? $"{nodePath}#{entry.Target!.Trim()}" : nodePath;
                var name = entry.MemberName.Trim();
                var field = entry.FieldName.Trim();
                string? type = ViewDeclarations.NormalizeTypeName(entry.DataType);
                var isCommand = entry.Kind == GodotDesignerBindingKind.Command;
                string? commandMethod = null;
                if (isCommand)
                {
                    GodotDesignerCdeRules.TryResolveCommandNames(name, out commandMethod, out name);
                    type = null;
                }
                targets[name] = (targetLabel, nodePath, index);

                if (checkedFields.Add(field) &&
                    (field == _windowName || Window.Members.ContainsKey(field) || field == "_Ready" || field == "Level" ||
                     field == "GetArchitecture" || field == "ResolveBoundControls" || field == "OnWindowReady"))
                    Error("OBFD206", $"窗口字段 '{field}' 与已有成员冲突。", targetLabel, nodePath, index);

                if (entry.Kind == GodotDesignerBindingKind.Component) continue;
                if (entry.Mode == GodotDesignerBindMode.TwoWay && Window.TwoWaySources.Contains(name))
                    Error("OBFD120", $"'{name}' 已有手写 TwoWay 绑定。", targetLabel, nodePath, index);

                bound.Add(name);
                var twoWay = entry.Mode == GodotDesignerBindMode.TwoWay;
                if (!isCommand && name.IndexOf('.') >= 0)
                {
                    MergeNestedPath(entry, name, field, type!, twoWay, targetLabel, nodePath, index);
                    ValidateConverters(entry, type!, targetLabel, nodePath, index);
                    continue;
                }
                var paramType = isCommand && !string.IsNullOrWhiteSpace(entry.CommandParameterType)
                    ? ViewDeclarations.NormalizeTypeName(entry.CommandParameterType!.Trim())
                    : null;

                if (isCommand)
                {
                    if (commandRows.TryGetValue(name, out var first))
                    {
                        var firstParam = string.IsNullOrWhiteSpace(first.CommandParameterType) ? null
                            : ViewDeclarations.NormalizeTypeName(first.CommandParameterType!.Trim());
                        if (firstParam != paramType || first.IsAsync != entry.IsAsync ||
                            GodotDesignerControlCatalog.EmptyToNull(first.CanExecute) != GodotDesignerControlCatalog.EmptyToNull(entry.CanExecute) ||
                            (entry.IsAsync && (first.AllowConcurrentExecutions != entry.AllowConcurrentExecutions ||
                                               first.CancelOnClose != entry.CancelOnClose)))
                        {
                            Error("OBFD214", $"命令 '{name}' 与节点 '{first.NodePath}' 配置的参数、CanExecute 或异步选项不一致。",
                                targetLabel, nodePath, index);
                            continue;
                        }
                    }
                    else
                    {
                        commandRows.Add(name, entry);
                        if (ownedCommands.Contains(name))
                            foreach (var deps in PropertyCommandDeps.Values)
                                deps.Remove(name);
                    }
                }

                if (Previous.Members.TryGetValue(name, out var previous) &&
                    !(isCommand ? previous.MatchesCommand(paramType) : previous.Matches(type, twoWay)))
                {
                    Conflict(entry, name, previous, type, paramType, targetLabel, nodePath, index);
                }

                if (View.Members.TryGetValue(name, out var manual))
                {
                    if (!(isCommand ? manual.MatchesCommand(paramType) : manual.Matches(type, twoWay)))
                    {
                        Conflict(entry, name, manual, type, paramType, targetLabel, nodePath, index);
                    }
                    else
                    {
                        _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Info,
                            isCommand ? "OBFD204" : "OBFD203", $"复用已有 View 成员 '{name}'。", targetLabel, nodePath, index));
                        if (!isCommand && manual.Observability == ViewDeclarations.ObservabilityKind.Unobservable)
                            ReportUnobservable(name, targetLabel, nodePath, index);
                        if (isCommand && !string.IsNullOrWhiteSpace(entry.CanExecute) &&
                            !string.Equals(manual.CanExecute, entry.CanExecute!.Trim(), StringComparison.Ordinal))
                        {
                            _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD214",
                                $"命令 '{name}' 由手写声明提供，Designer 中的 CanExecute='{entry.CanExecute}' 不会覆盖手写特性。",
                                targetLabel, nodePath, index));
                        }
                        if (isCommand && entry.CanExecuteDependsOn != null)
                        {
                            foreach (var dep in entry.CanExecuteDependsOn)
                                pendingCommandDeps.Add((name, dep, targetLabel, nodePath, index));
                        }
                    }

                    if (!isCommand)
                        ValidateConverters(entry, type!, targetLabel, nodePath, index);
                    continue;
                }

                // Rename check compares per (field, effective target) so adding a new target on
                // an existing multi-target control never triggers a false rename error.
                if (previous == null && TryFindPreviousFieldTargetSource(field, entry, out var oldSource) &&
                    !string.Equals(oldSource, name, StringComparison.Ordinal))
                {
                    Error("OBFD209", $"'{oldSource}' → '{name}' 可能重命名共享成员。请先检查其他窗口与引擎的引用，确认后先解绑并生成，再添加新成员。",
                        targetLabel, nodePath, index);
                }

                if (isCommand)
                {
                    var methodKey = commandMethod!;
                    var explicitCanExec = GodotDesignerControlCatalog.EmptyToNull(entry.CanExecute);
                    var canExec = explicitCanExec;
                    if (!ownedCommands.Contains(name) && PreviousCommands.TryGetValue(methodKey, out var prevCmd))
                    {
                        if (canExec == null && prevCmd.CanExecute != null)
                        {
                            canExec = prevCmd.CanExecute;
                        }
                        else if (canExec != null && prevCmd.CanExecute != null &&
                                 !string.Equals(canExec, prevCmd.CanExecute, StringComparison.Ordinal))
                        {
                            Error("OBFD214",
                                $"命令 '{name}' 已存在生成声明 CanExecute='{prevCmd.CanExecute}'，与当前配置 '{canExec}' 冲突。",
                                targetLabel, nodePath, index);
                        }
                    }
                    if (entry.IsAsync)
                    {
                        var asyncPlan = new GodotDesignerCommandPlan
                        {
                            MethodName = methodKey,
                            CommandName = name,
                            IsAsync = true,
                            ParameterType = paramType,
                            AllowConcurrentExecutions = entry.AllowConcurrentExecutions,
                            CancelOnClose = entry.CancelOnClose,
                            CanExecute = canExec,
                            HasManualDeclaration = true,
                        };
                        if (_sources.ViewManualSource != null)
                        {
                            Error("OBFD214",
                                $"异步命令 '{name}' 无法在已有手写 '{_viewName}.cs' 时写入 .g.cs；请在 '{_viewName}.cs' 中添加 [RelayCommand] {methodKey} 方法。",
                                targetLabel, nodePath, index);
                        }
                        else if (!NewAsyncCommands.Any(c => c.CommandName == name))
                        {
                            NewAsyncCommands.Add(asyncPlan);
                        }
                    }
                    else
                    {
                        Commands[methodKey] = new GodotDesignerCommandPlan
                        {
                            MethodName = methodKey,
                            CommandName = name,
                            IsAsync = false,
                            ParameterType = paramType,
                            AllowConcurrentExecutions = false,
                            CancelOnClose = true,
                            CanExecute = canExec,
                        };
                    }

                    if (canExec != null)
                        pendingCanExecutes.Add((entry, methodKey, name, canExec, paramType, index));
                    if (entry.CanExecuteDependsOn != null)
                    {
                        foreach (var dep in entry.CanExecuteDependsOn)
                            pendingCommandDeps.Add((name, dep, targetLabel, nodePath, index));
                    }
                }
                else
                {
                    Properties[name] = type!;
                    if (twoWay && !entry.HasConvertBack &&
                        entry.ControlType is "LineEdit" or "TextEdit" &&
                        ViewDeclarations.NormalizeTypeName(type!) is "int" or "long" or "float" or "double" or "decimal")
                        NeedsOnBindingParseError = true;
                    ValidateConverters(entry, type!, targetLabel, nodePath, index);
                }
            }

            var retained = new HashSet<string>(_oldWindow.Bindings.Values.SelectMany(list => list), StringComparer.Ordinal);
            foreach (var pair in Previous.Members)
            {
                if (!pair.Value.Readable) continue;
                retained.Add(pair.Key);
                if (!View.Members.TryGetValue(pair.Key, out var replacement)) continue;
                var compatible = pair.Value.Command
                    ? replacement.MatchesCommand(pair.Value.ParameterType)
                    : replacement.Matches(pair.Value.Type, !pair.Value.Command);
                if (!compatible)
                    Error("OBFD206", $"手写成员 '{pair.Key}' 与已生成的共享成员不兼容。", pair.Key);
                if (pair.Value.Command && View.Hooks.Contains("On" + pair.Value.SourceName))
                    Error("OBFD206", $"'{pair.Key}' 已有业务钩子，请先迁移 On{pair.Value.SourceName}() 的实现再替换命令。", pair.Key);
                if (pair.Value.Command) Commands.Remove(pair.Value.SourceName);
                else { Properties.Remove(pair.Key); PropertyCommandDeps.Remove(pair.Key); }
            }

            foreach (var name in retained.Except(bound).OrderBy(n => n, StringComparer.Ordinal))
                _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD205",
                    $"已保留未绑定的共享成员 '{name}'。无法确认其他窗口或引擎的引用，删除前请单独检查。", name));

            foreach (var item in pendingCanExecutes)
                ValidateCanExecute(item.Entry, item.CommandName, item.CanExecuteName, item.ParamType, item.Index);

            foreach (var (cmdName, depName, label, nodePath, index) in pendingCommandDeps)
            {
                if (Properties.ContainsKey(depName))
                {
                    if (!PropertyCommandDeps.TryGetValue(depName, out var deps))
                        PropertyCommandDeps[depName] = deps = new SortedSet<string>(StringComparer.Ordinal);
                    deps.Add(cmdName);
                }
                else if (View.Members.TryGetValue(depName, out var manualDep) && !manualDep.Command && manualDep.Readable)
                {
                    if (manualDep.Observability == ViewDeclarations.ObservabilityKind.Observable)
                    {
                        var already = View.NotifyCommandSources.TryGetValue(cmdName, out var src) && src.Contains(depName);
                        if (!already)
                        {
                            _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD216",
                                $"属性 '{depName}' 在手写 View 中声明；请在其后备字段 '{manualDep.SourceName}' 上添加 [NotifyCanExecuteChangedFor(nameof({cmdName}))]。",
                                label, nodePath, index));
                        }
                    }
                    else if (manualDep.Observability == ViewDeclarations.ObservabilityKind.BindableProperty)
                    {
                        _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD216",
                            $"'{depName}' 是 BindableProperty；请在 '{_viewName}.cs' 中订阅 {depName}.Bind(_ => NotifyCommandStateChanged(nameof({cmdName})))。",
                            label, nodePath, index));
                    }
                    else
                    {
                        _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD216",
                            $"'{depName}' 不是可观察属性；变化时请在 '{_viewName}.cs' 中显式调用 NotifyCommandStateChanged(nameof({cmdName}))。",
                            label, nodePath, index));
                    }
                }
                else
                {
                    Error("OBFD214", $"命令 '{cmdName}' 的 CanExecute 依赖属性 '{depName}' 在 '{_viewName}' 中不存在或不是可读数据属性。",
                        label, nodePath, index);
                }
            }

            // Include implicit CDE output names in collision checks, even for the old members
            // that no longer appear in this window's bindings.
            void Reserve(string name, string target, bool hook = false)
            {
                if (!names.Add(name) || View.Members.ContainsKey(name) && !(hook && View.Hooks.Contains(name)))
                {
                    targets.TryGetValue(target, out var info);
                    Error("OBFD206", $"无法生成 '{target}'，名称 '{name}' 已被占用。",
                        info.Label ?? target, info.NodePath, info.Index == 0 && !targets.ContainsKey(target) ? -1 : info.Index);
                }
            }
            foreach (var property in Properties.Keys)
            {
                GodotDesignerCdeRules.TryBuildBackingFieldName(property, out var field, out _);
                Reserve(property, property);
                Reserve(field, property);
            }
            foreach (var cmd in Commands.Values)
            {
                Reserve(cmd.MethodName, cmd.CommandName);
                Reserve(cmd.CommandName, cmd.CommandName);
                Reserve("On" + cmd.MethodName, cmd.CommandName, hook: true);
            }
        }

        private void MergeNestedPath(GodotDesignerBindingEntry entry, string path, string field,
            string expectedType, bool twoWay, string targetLabel, string nodePath, int index)
        {
            var segments = path.Split('.');
            var rootName = segments[0];
            ViewDeclarations.Member? rootMember = null;
            if (!View.Members.TryGetValue(rootName, out rootMember) &&
                !Previous.Members.TryGetValue(rootName, out rootMember))
            {
                Error("OBFD214",
                    $"嵌套路径 '{path}' 的根属性 '{rootName}' 在 '{_viewName}' 中不存在，请先在 View 中声明该属性。",
                    targetLabel, nodePath, index);
                return;
            }
            if (!rootMember!.Readable)
            {
                Error("OBFD206", $"嵌套路径 '{path}' 的根属性 '{rootName}' 不可读。", targetLabel, nodePath, index);
                return;
            }

            if (TryFindPreviousFieldTargetSource(field, entry, out var oldSource) &&
                !string.Equals(oldSource, path, StringComparison.Ordinal))
            {
                Error("OBFD209", $"'{oldSource}' → '{path}' 可能重命名共享成员。请先检查其他窗口与引擎的引用，确认后先解绑并生成，再添加新成员。",
                    targetLabel, nodePath, index);
            }

            var unobservable = new List<string>();
            if (rootMember.Observability == ViewDeclarations.ObservabilityKind.Unobservable)
                unobservable.Add($"{_viewName}.{rootName} (AUIView 首段，需手动 NotifyPropertyChanged 或 RefreshBindings())");

            var currentTypeName = ViewDeclarations.NormalizeTypeName(rootMember.Type).TrimEnd('?');
            var currentMember = rootMember;
            var declaringType = View;
            var resolvedAll = true;
            string? unresolvedHint = null;
            for (var s = 1; s < segments.Length; s++)
            {
                var ownerType = declaringType.MemberTypeCandidates(currentTypeName)
                    .Select(candidate => ResolveProjectType?.Invoke(candidate))
                    .FirstOrDefault(type => type != null);
                if (ownerType == null)
                {
                    resolvedAll = false;
                    unresolvedHint = $"未在项目源码中找到类型 '{currentTypeName}'，嵌套路径 '{path}' 的后续段将在编译时由 Roslyn 校验。";
                    break;
                }
                if (twoWay && ownerType.IsValueType)
                {
                    Error("OBFD115",
                        $"TwoWay 嵌套路径 '{path}' 不能穿透值类型中间段 '{currentTypeName}'，请改用 OneWay 或使用引用类型。",
                        targetLabel, nodePath, index);
                    return;
                }
                if (!ownerType.Members.TryGetValue(segments[s], out var segMember) || !segMember.Readable)
                {
                    Error("OBFD128",
                        $"嵌套路径 '{path}' 的段 '{currentTypeName}.{segments[s]}' 不存在或不可读。",
                        targetLabel, nodePath, index);
                    return;
                }
                var isLeaf = s == segments.Length - 1;
                if (segMember.Observability == ViewDeclarations.ObservabilityKind.Unobservable &&
                    !ownerType.ImplementsNotifyPropertyChanged)
                {
                    unobservable.Add($"{currentTypeName}.{segments[s]}");
                }
                if (isLeaf && twoWay && !segMember.Writable)
                {
                    Error("OBFD115",
                        $"TwoWay 嵌套路径 '{path}' 的末段 '{currentTypeName}.{segments[s]}' 只读，请改用 OneWay。",
                        targetLabel, nodePath, index);
                }
                declaringType = ownerType;
                currentMember = segMember;
                currentTypeName = ViewDeclarations.NormalizeTypeName(segMember.Type).TrimEnd('?');
            }

            if (twoWay && !entry.HasConvertBack &&
                entry.ControlType is "LineEdit" or "TextEdit" &&
                ViewDeclarations.NormalizeTypeName(expectedType) is "int" or "long" or "float" or "double" or "decimal")
                NeedsOnBindingParseError = true;

            if (resolvedAll && !string.Equals(ViewDeclarations.NormalizeTypeName(currentMember.Type),
                    ViewDeclarations.NormalizeTypeName(expectedType), StringComparison.Ordinal) &&
                !IsCompatibleType(currentMember.Type, expectedType, _ns))
            {
                Error("OBFD206",
                    $"嵌套路径 '{path}' 的实际类型 '{currentMember.Type}' 与配置类型 '{expectedType}' 不兼容。",
                    targetLabel, nodePath, index);
            }

            if (unobservable.Count > 0 || unresolvedHint != null)
            {
                var parts = new List<string>(2);
                if (unobservable.Count > 0)
                    parts.Add($"嵌套路径 '{path}' 包含非可观察段：{string.Join("、", unobservable)}；变化时需显式调用 NotifyPropertyChanged、实现 INotifyPropertyChanged/BindableProperty 或调用 RefreshBindings()/重绑。路径任意中间节点为空时将跳过转换并清空显示。");
                if (unresolvedHint != null)
                    parts.Add(unresolvedHint);
                _diagnostics.Add(new GodotDesignerDiagnostic(
                    unobservable.Count > 0 ? GodotDesignerSeverity.Warning : GodotDesignerSeverity.Info,
                    "OBFD213", string.Join(" ", parts), targetLabel, nodePath, index));
            }
        }

        private bool TryFindPreviousFieldTargetSource(string field, GodotDesignerBindingEntry entry, out string source)
        {
            source = string.Empty;
            if (!_oldWindow.BoundAttributes.TryGetValue(field, out var list))
                return false;
            var isCommand = entry.Kind == GodotDesignerBindingKind.Command;
            var target = entry.HasExplicitTarget ? entry.Target!.Trim() : null;
            var match = list.FirstOrDefault(a => a.IsCommand == isCommand &&
                string.Equals(a.Target, target, StringComparison.Ordinal));
            if (match == null) return false;
            source = match.Source;
            return true;
        }

        private void ReportUnobservable(string name, string targetLabel, string nodePath, int index) =>
            _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Warning, "OBFD213",
                GodotDesignerControlCatalog.FormatUnobservableHint(name, View.NotifyPropertySources),
                targetLabel, nodePath, index));

        private void ValidateCanExecute(GodotDesignerBindingEntry entry, string commandName, string methodName, string? paramType, int index)
        {
            var nodePath = entry.NodePath.Trim();
            if (!View.Methods.TryGetValue(methodName, out var candidates))
            {
                if (_sources.ViewManualSource == null)
                {
                    // Prefer parameterless stub if any sharing command takes no parameter.
                    // A parameterless predicate is valid for all commands sharing this method.
                    if (!NewViewCanExecuteStubs.TryGetValue(methodName, out var existingParam))
                        NewViewCanExecuteStubs[methodName] = paramType;
                    else if (existingParam != paramType)
                        NewViewCanExecuteStubs[methodName] = null;
                }
                else
                {
                    var paramSig = paramType == null ? string.Empty : $"{paramType} value";
                    Error("OBFD214",
                        $"找不到命令 '{commandName}' 的 CanExecute 方法 '{methodName}'；请在 '{_viewName}.cs' 中添加: private bool {methodName}({paramSig}) => true;",
                        nodePath, nodePath, index);
                }
                return;
            }

            var valid = candidates.Any(sig =>
                !sig.IsStatic && !sig.IsGeneric && !sig.HasUnsupportedModifier && sig.ReturnsBool &&
                (sig.ParameterTypes.Count == 0 ||
                 (sig.ParameterTypes.Count == 1 && !sig.IsOut[0] && paramType != null &&
                  IsCompatibleType(paramType, sig.ParameterTypes[0], _ns))));
            if (!valid)
            {
                var paramDesc = paramType == null ? "()" : $"() 或 ({paramType})";
                Error("OBFD214", $"CanExecute 方法 '{_viewName}.{methodName}' 签名不兼容；要求非静态、非泛型、返回 bool，参数为 {paramDesc}。",
                    nodePath, nodePath, index);
            }
        }

        private static bool IsCompatibleType(string fromType, string toType, string defaultNs)
        {
            if (GodotDesignerControlCatalog.IsImplicitlyAssignable(fromType, toType))
                return true;
            // Hand-written scripts often import `using Godot;` or live in the same namespace.
            if (defaultNs.Length > 0)
            {
                if (fromType.IndexOf('.') < 0 && GodotDesignerControlCatalog.IsImplicitlyAssignable(defaultNs + "." + fromType, toType))
                    return true;
                if (toType.IndexOf('.') < 0 && GodotDesignerControlCatalog.IsImplicitlyAssignable(fromType, defaultNs + "." + toType))
                    return true;
            }
            if (toType.StartsWith("Godot.", StringComparison.Ordinal) &&
                string.Equals(fromType, toType.Substring("Godot.".Length), StringComparison.Ordinal))
                return true;
            if (fromType.StartsWith("Godot.", StringComparison.Ordinal) &&
                string.Equals(fromType.Substring("Godot.".Length), toType, StringComparison.Ordinal))
                return true;
            return false;
        }

        private void ValidateConverters(GodotDesignerBindingEntry entry, string dataType, string targetLabel, string nodePath, int index)
        {
            if (!entry.HasConverter && !entry.HasConvertBack)
                return;

            var isExternal = entry.HasConverterType;
            var ownerName = isExternal ? entry.ConverterType!.Trim().Replace("global::", string.Empty) : _windowName;
            ViewDeclarations? owner = null;
            if (isExternal)
            {
                if (!ConverterTypes.TryGetValue(ownerName, out owner))
                {
                    if (ownerName.IndexOf('.') < 0 && _ns.Length > 0 && ConverterTypes.TryGetValue(_ns + "." + ownerName, out owner))
                    {
                        ownerName = _ns + "." + ownerName;
                        ResolvedConverterTypes[index] = ownerName;
                    }
                    else
                    {
                        _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Info, "OBFD215",
                            $"未在项目源码中找到外部转换类型 '{ownerName}'（可能来自程序集引用），将在编译时由 Roslyn 校验。",
                            targetLabel, nodePath, index));
                        return;
                    }
                }
                else
                {
                    ResolvedConverterTypes[index] = ownerName;
                }
            }
            else
            {
                owner = Window;
            }

            var isBuiltIn = GodotDesignerControlCatalog.TryGet(entry.ControlType, out var ctrlSpec);
            var expectedTargetType = GodotDesignerControlCatalog.ExpectedTargetType(entry, ctrlSpec, isBuiltIn);
            var hasFormat = !string.IsNullOrEmpty(entry.Format);
            var forwardReturnType = hasFormat ? "object" : (expectedTargetType ?? "object");

            // Match Roslyn's converter ranking: identity costs zero, implicit conversion costs one.
            int Cost(string from, string to) =>
                IsCompatibleType(from, to, _ns) && IsCompatibleType(to, from, _ns) ? 0 : 1;
            void Ambiguous(string method) =>
                Error("OBFD215", $"转换方法 '{ownerName}.{method}' 存在多个同等匹配的重载。",
                    targetLabel, nodePath, index);
            var controlValueType = isBuiltIn ? GodotDesignerControlCatalog.DefaultControlValueType(ctrlSpec) : "string";

            if (entry.HasConverter)
            {
                var name = entry.Converter!.Trim();
                if (!owner.Methods.TryGetValue(name, out var candidates))
                {
                    if (!isExternal && _sources.WindowManualSource == null)
                    {
                        var returnType = forwardReturnType == "object" ? "string" : forwardReturnType;
                        if (NewWindowConverterStubs.TryGetValue(name, out var prevStub) &&
                            (prevStub.IsTryConvertBack || prevStub.ParameterType != dataType || prevStub.ReturnOrOutType != returnType))
                        {
                            Error("OBFD215", $"本地转换方法骨架 '{name}' 存在不兼容的多处签名需求，请改用不同方法名或手动实现。",
                                targetLabel, nodePath, index);
                        }
                        else
                        {
                            NewWindowConverterStubs[name] = new GodotDesignerConverterStub
                            {
                                Name = name,
                                ParameterType = dataType,
                                ReturnOrOutType = returnType,
                                IsTryConvertBack = false,
                            };
                        }
                    }
                    else
                    {
                        Error("OBFD215",
                            $"在 '{ownerName}' 中找不到转换方法 '{name}'；请添加 {(isExternal ? "public static " : "private ")}{(forwardReturnType == "object" ? "string" : forwardReturnType)} {name}({dataType} value)。",
                            targetLabel, nodePath, index);
                    }
                }
                else
                {
                    var matched = candidates.Where(sig =>
                        !sig.IsGeneric && !sig.HasUnsupportedModifier && sig.ReturnType != "void" &&
                        (!isExternal || (sig.IsStatic && sig.IsPublicOrInternal)) &&
                        sig.ParameterTypes.Count == 1 && !sig.IsOut[0] &&
                        IsCompatibleType(dataType, sig.ParameterTypes[0], _ns) &&
                        (hasFormat || expectedTargetType == null || IsCompatibleType(sig.ReturnType, expectedTargetType, _ns)))
                        .Select(sig => Cost(dataType, sig.ParameterTypes[0]) +
                            (hasFormat || expectedTargetType == null ? 0 : Cost(sig.ReturnType, expectedTargetType)))
                        .OrderBy(rank => rank).Take(2).ToArray();
                    if (matched.Length == 2 && matched[0] == matched[1] && (hasFormat || expectedTargetType != null))
                        Ambiguous(name);
                    else if (matched.Length == 0)
                    {
                        Error("OBFD215",
                            $"转换方法 '{ownerName}.{name}' 签名不兼容；期望 {(isExternal ? "public static " : "")}{forwardReturnType} {name}({dataType})。",
                            targetLabel, nodePath, index);
                    }
                }
            }

            if (entry.HasConvertBack)
            {
                var name = entry.ConvertBack!.Trim();
                if (!owner.Methods.TryGetValue(name, out var candidates))
                {
                    if (!isExternal && _sources.WindowManualSource == null)
                    {
                        if (NewWindowConverterStubs.TryGetValue(name, out var prevStub) &&
                            (!prevStub.IsTryConvertBack || prevStub.ParameterType != controlValueType || prevStub.ReturnOrOutType != dataType))
                        {
                            Error("OBFD215", $"本地反向转换方法骨架 '{name}' 存在不兼容的多处签名需求，请改用不同方法名或手动实现。",
                                targetLabel, nodePath, index);
                        }
                        else
                        {
                            NewWindowConverterStubs[name] = new GodotDesignerConverterStub
                            {
                                Name = name,
                                ParameterType = controlValueType,
                                ReturnOrOutType = dataType,
                                IsTryConvertBack = true,
                            };
                            NeedsOnBindingParseError = true;
                        }
                    }
                    else
                    {
                        Error("OBFD215",
                            $"在 '{ownerName}' 中找不到反向转换方法 '{name}'；请添加 {(isExternal ? "public static " : "private ")}bool {name}({controlValueType} value, out {dataType} result)。",
                            targetLabel, nodePath, index);
                    }
                }
                else
                {
                    var matchedDirect = candidates.Where(sig =>
                        !sig.IsGeneric && !sig.HasUnsupportedModifier &&
                        (!isExternal || (sig.IsStatic && sig.IsPublicOrInternal)) &&
                        sig.ParameterTypes.Count == 1 && !sig.IsOut[0] && sig.ReturnType != "void" &&
                        IsCompatibleType(controlValueType, sig.ParameterTypes[0], _ns) &&
                        IsCompatibleType(sig.ReturnType, dataType, _ns)).ToList();
                    var matchedTry = candidates.Where(sig =>
                        !sig.IsGeneric && !sig.HasUnsupportedModifier &&
                        (!isExternal || (sig.IsStatic && sig.IsPublicOrInternal)) &&
                        sig.ParameterTypes.Count == 2 && !sig.IsOut[0] && sig.IsOut[1] && sig.ReturnsBool &&
                        IsCompatibleType(controlValueType, sig.ParameterTypes[0], _ns) &&
                        IsCompatibleType(sig.ParameterTypes[1], dataType, _ns)).ToList();
                    if (matchedDirect.Count == 0 && matchedTry.Count == 0)
                    {
                        Error("OBFD215",
                            $"反向转换方法 '{ownerName}.{name}' 签名不兼容；期望 '{dataType} {name}({controlValueType})' 或 'bool {name}({controlValueType}, out {dataType})'。",
                            targetLabel, nodePath, index);
                    }
                    else
                    {
                        var best = matchedDirect.Concat(matchedTry)
                            .Select(sig => (Method: sig, Rank: Cost(controlValueType, sig.ParameterTypes[0]) +
                                Cost(sig.ParameterTypes.Count == 1 ? sig.ReturnType : sig.ParameterTypes[1], dataType)))
                            .OrderBy(match => match.Rank).Take(2).ToArray();
                        if (best.Length == 2 && best[0].Rank == best[1].Rank)
                            Ambiguous(name);
                        else if (best[0].Method.ParameterTypes.Count == 2)
                            NeedsOnBindingParseError = true;
                    }
                }
            }
        }

        private void Conflict(GodotDesignerBindingEntry entry, string name, ViewDeclarations.Member member,
            string? type, string? paramType, string targetLabel, string nodePath, int index)
        {
            var actual = member.Command ? $"Command({member.ParameterType ?? ""})" : member.Type;
            var expected = type ?? $"Command({paramType ?? ""})";
            Error("OBFD206", $"'{name}' 需要可读{(entry.Mode == GodotDesignerBindMode.TwoWay ? "写" : "")}的 '{expected}'，" +
                $"已有声明 '{member.SourceName}' ({actual}) 的类型、访问权限或签名不兼容。", targetLabel, nodePath, index);
        }

        private void Error(string code, string message, string target, string? nodePath = null, int bindingIndex = -1) =>
            _diagnostics.Add(new GodotDesignerDiagnostic(GodotDesignerSeverity.Error, code, message, target, nodePath, bindingIndex));
    }
}
#endif
