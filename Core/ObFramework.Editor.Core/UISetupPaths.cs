#nullable enable
using System;
using System.Collections.Generic;

namespace ObFramework.Editor.Core
{
    /// <summary>Pure path normalization rules shared by setup validation, generation and the Editor glue.</summary>
    public static class UISetupPaths
    {
        /// <summary>True for rooted paths on Windows or Unix (drive, UNC, leading slash).</summary>
        public static bool IsAbsolutePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            var value = path!.Trim();
            if (value[0] == '/' || value[0] == '\\')
                return true;
            if (value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' &&
                (value[2] == '/' || value[2] == '\\'))
                return true;
            if (value.Length >= 2 && char.IsLetter(value[0]) && value[1] == ':')
                return true;
            return false;
        }

        /// <summary>Normalizes an absolute development root to forward slashes without a trailing separator.</summary>
        public static bool TryNormalizeRoot(string? root, out string normalized, out string? error)
        {
            normalized = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(root))
            {
                error = "setup.json 'root' is required and must be an absolute development path.";
                return false;
            }

            var value = root!.Trim();
            if (!IsAbsolutePath(value))
            {
                error = "setup.json 'root' must be an absolute path: '" + value + "'.";
                return false;
            }

            var unified = value.Replace('\\', '/');
            while (unified.Length > 1 && unified[unified.Length - 1] == '/')
                unified = unified.Substring(0, unified.Length - 1);
            if (unified.Length > 2 && unified[unified.Length - 1] == ':' && char.IsLetter(unified[0]))
                unified += "/";

            normalized = unified;
            return true;
        }

        /// <summary>
        /// Normalizes one module-relative path (forward slashes, no <c>.</c>/<c>..</c> segments).
        /// Absolute paths and escaping segments are rejected so a setup path can never leave the root.
        /// </summary>
        public static bool TryNormalizeModuleRelative(
            string? path,
            string description,
            out string normalized,
            out string? error)
        {
            normalized = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "The " + description + " path must not be empty.";
                return false;
            }

            var value = path!.Trim();
            if (IsAbsolutePath(value))
            {
                error = "The " + description + " path must be module-relative, not absolute: '" + value + "'.";
                return false;
            }

            var segments = value.Replace('\\', '/').Split('/');
            var kept = new List<string>(segments.Length);
            foreach (var segment in segments)
            {
                if (segment.Length == 0 || segment == ".")
                    continue;
                if (segment == "..")
                {
                    error = "The " + description + " path must not contain '..' segments: '" + value + "'.";
                    return false;
                }
                if (segment.IndexOf(':') >= 0)
                {
                    error = "The " + description + " path contains an invalid segment: '" + value + "'.";
                    return false;
                }

                kept.Add(segment);
            }

            if (kept.Count == 0)
            {
                error = "The " + description + " path must not be empty: '" + value + "'.";
                return false;
            }

            normalized = string.Join("/", kept);
            return true;
        }

        /// <summary>
        /// True when a resource key looks like a file system path (absolute, UNC, backslash form, or
        /// below the development root). Such values must never become runtime asset addresses.
        /// </summary>
        public static bool LooksLikeFileSystemPath(string? resourceKey, string? developmentRoot)
        {
            if (string.IsNullOrWhiteSpace(resourceKey))
                return false;

            var key = resourceKey!.Trim();
            if (key.IndexOf('\\') >= 0)
                return true;
            if (IsAbsolutePath(key))
                return true;

            if (!string.IsNullOrEmpty(developmentRoot))
            {
                var root = developmentRoot!.TrimEnd('/');
                if (key.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, root, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Normalizes a project-relative output file path used for generated sources.</summary>
        public static bool TryNormalizeProjectFile(
            string? path,
            string description,
            out string normalized,
            out string? error)
        {
            normalized = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "The " + description + " file path must not be empty.";
                return false;
            }

            if (!TryNormalizeModuleRelative(path, description, out var relative, out error))
                return false;

            if (!relative.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                error = "The " + description + " file path must end with '.cs': '" + path + "'.";
                return false;
            }

            normalized = relative;
            return true;
        }
    }
}
