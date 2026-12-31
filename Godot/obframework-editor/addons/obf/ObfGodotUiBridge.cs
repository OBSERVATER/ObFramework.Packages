#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using ObFramework.GodotEditor.Designer;

namespace ObFramework.GodotEditor
{
    // Pure Godot node inspection helper with no dependency on editor status or communication.
    internal static class GodotUiControlResolver
    {
        public static string? ResolveSupportedControlType(Node node) => node switch
        {
            Control when node.HasMeta(GodotDesignerMetadataCodec.MetadataKey) &&
                GodotDesignerMetadataCodec.TryDeserialize(node.GetMeta(GodotDesignerMetadataCodec.MetadataKey).AsString(),
                    out var config, out _) && config.IsComponent => "AUIComponent",
            HSlider => "HSlider",
            VSlider => "VSlider",
            RichTextLabel => "RichTextLabel",
            Label => "Label",
            LineEdit => "LineEdit",
            TextEdit => "TextEdit",
            CheckBox => "CheckBox",
            CheckButton => "CheckButton",
            Button => "Button",
            _ => null,
        };

        /// <summary>Allows explicit-target bindings on any Godot Control while keeping auto-batch scoped to built-ins.</summary>
        public static string? ResolveBindableControlType(Node node) =>
            ResolveSupportedControlType(node) ?? (node is Control ? node.GetClass() : null);

        public static void CollectWindowCandidates(Node node, List<Node> results)
        {
            if (!GodotObject.IsInstanceValid(node))
                return;
            if (node is Control || node.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
                results.Add(node);

            void CollectNested(Node parent)
            {
                foreach (var child in parent.GetChildren())
                {
                    if (child is Control && child.HasMeta(GodotDesignerMetadataCodec.MetadataKey))
                        results.Add(child);
                    CollectNested(child);
                }
            }
            CollectNested(node);
        }

        public static Dictionary<string, GodotDesignerSceneNodeInfo> CollectSnapshot(Node? windowRoot, GodotDesignerConfig config)
        {
            var map = new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal);
            if (windowRoot == null || !GodotObject.IsInstanceValid(windowRoot))
                return map;
            foreach (var binding in config.Bindings)
            {
                var path = binding.NodePath.Trim();
                if (path.Length == 0 || map.ContainsKey(path))
                    continue;
                var child = windowRoot.GetNodeOrNull(path);
                if (child == null || !windowRoot.IsAncestorOf(child) || windowRoot.GetPathTo(child).ToString() != path)
                    continue;
                map.Add(path, new GodotDesignerSceneNodeInfo(path, ResolveSupportedControlType(child) ?? child.GetClass()));
            }
            return map;
        }

        public static Dictionary<string, GodotDesignerSceneNodeInfo> CollectAllSupportedNodes(Node windowRoot)
        {
            var map = new Dictionary<string, GodotDesignerSceneNodeInfo>(StringComparer.Ordinal);
            if (!GodotObject.IsInstanceValid(windowRoot))
                return map;

            void Walk(Node parent)
            {
                foreach (var child in parent.GetChildren())
                {
                    if (!GodotObject.IsInstanceValid(child))
                        continue;
                    var type = ResolveSupportedControlType(child);
                    if (type != null)
                    {
                        var path = windowRoot.GetPathTo(child).ToString();
                        if (!map.ContainsKey(path))
                            map.Add(path, new GodotDesignerSceneNodeInfo(path, type));
                        // Child AUIComponents own their own descendants.
                        if (type == "AUIComponent")
                            continue;
                    }
                    Walk(child);
                }
            }
            Walk(windowRoot);
            return map;
        }
    }
}
#endif
