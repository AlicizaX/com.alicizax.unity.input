#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using UnityEngine;

namespace AlicizaX.Input
{
    [CreateAssetMenu(menuName = "AlicizaX/Input/Glyph Database", fileName = "InputGlyphDatabase")]
    public sealed class InputGlyphDatabase : ScriptableObject
    {
        private const int InitialProfileCapacity = 8;

        [SerializeField] private Sprite placeholderSprite;
        [SerializeField] private Profile[] profiles = Array.Empty<Profile>();

        // 按 InputProfile 枚举值分桶，回退链在构建时展平：查询只对图标键做一次哈希。
        [NonSerialized] private Dictionary<string, Entry>[] _entriesByProfile;
        [NonSerialized] private bool _cacheBuilt;

        /// <summary>
        /// 图标缺失时使用的占位图。
        /// </summary>
        public Sprite Placeholder => placeholderSprite;

        private void OnEnable()
        {
            BuildCache();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            BuildCache();
        }

        public void EditorRefreshCache()
        {
            BuildCache();
        }
#endif

        /// <summary>
        /// 查询指定 Profile 和图标键的明确条目（含回退链）。找不到时返回 false，不回退占位图。
        /// </summary>
        public bool TryGetGlyph(string profileId, string glyphKey, out Sprite sprite, out string tmpName)
        {
            if (InputProfileCatalog.TryGet(profileId, out InputProfileInfo info))
            {
                return TryGetGlyph(info.Profile, glyphKey, out sprite, out tmpName);
            }

            sprite = null;
            tmpName = null;
            return false;
        }

        /// <summary>
        /// 查询指定 Profile 和图标键的 Sprite（含回退链）。找不到明确条目时返回 false。
        /// </summary>
        public bool TryGetSprite(string profileId, string glyphKey, out Sprite sprite)
        {
            return TryGetGlyph(profileId, glyphKey, out sprite, out _) && sprite != null;
        }

        internal bool TryGetGlyph(InputWatch.InputProfile profile, string glyphKey, out Sprite sprite, out string tmpName)
        {
            sprite = null;
            tmpName = null;
            BuildCacheIfNeeded();
            int index = (int)profile;
            Dictionary<string, Entry> entries = index >= 0 && index < _entriesByProfile.Length ? _entriesByProfile[index] : null;
            if (entries == null || string.IsNullOrEmpty(glyphKey) || !entries.TryGetValue(glyphKey, out Entry entry))
            {
                return false;
            }

            tmpName = entry.ResolvedTMPName;
            sprite = entry.Sprite;
            return sprite != null || !string.IsNullOrEmpty(tmpName);
        }

        /// <summary>
        /// 构建设置时把每个 Profile 的回退链展平为该 Profile 自己的查找表，查询只做一次字典命中。
        /// 只有 <see cref="InputProfileCatalog"/> 里的 Profile 有查找表；其他 ID 只能作为回退目标。
        /// </summary>
        private void BuildCache()
        {
            int bucketCount = InputProfileCatalog.All.Count;
            if (_entriesByProfile == null || _entriesByProfile.Length != bucketCount)
            {
                _entriesByProfile = new Dictionary<string, Entry>[bucketCount];
            }
            else
            {
                Array.Clear(_entriesByProfile, 0, bucketCount);
            }

            var profilesById = new Dictionary<string, Profile>(InitialProfileCapacity, StringComparer.OrdinalIgnoreCase);
            int profileCount = profiles != null ? profiles.Length : 0;
            for (int i = 0; i < profileCount; i++)
            {
                Profile profile = profiles[i];
                if (profile == null || string.IsNullOrWhiteSpace(profile.Id))
                {
                    continue;
                }

                profile.BuildCache();
                profilesById[profile.Id] = profile;
            }

            if (profileCount == 0)
            {
                _cacheBuilt = true;
                return;
            }

            var glyphKeys = new List<string>(64);
            var seenGlyphKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < profileCount; i++)
            {
                Profile profile = profiles[i];
                if (profile == null)
                {
                    continue;
                }

                profile.AppendGlyphKeys(glyphKeys, seenGlyphKeys);
            }

            var queue = new List<Profile>(InitialProfileCapacity);
            var visited = new List<string>(InitialProfileCapacity);
            for (int i = 0; i < profileCount; i++)
            {
                Profile owner = profiles[i];
                if (owner == null
                    || string.IsNullOrWhiteSpace(owner.Id)
                    || !InputProfileCatalog.TryGet(owner.Id, out InputProfileInfo info))
                {
                    continue;
                }

                var entries = new Dictionary<string, Entry>(glyphKeys.Count, StringComparer.OrdinalIgnoreCase);
                for (int keyIndex = 0; keyIndex < glyphKeys.Count; keyIndex++)
                {
                    string glyphKey = glyphKeys[keyIndex];
                    Entry entry = ResolveEntry(owner, glyphKey, profilesById, queue, visited);
                    if (entry != null)
                    {
                        entries[glyphKey] = entry;
                    }
                }

                _entriesByProfile[(int)info.Profile] = entries;
            }

            _cacheBuilt = true;
        }

        private static Entry ResolveEntry(
            Profile owner,
            string glyphKey,
            Dictionary<string, Profile> profilesById,
            List<Profile> queue,
            List<string> visited)
        {
            queue.Clear();
            visited.Clear();
            queue.Add(owner);
            visited.Add(owner.Id);

            for (int index = 0; index < queue.Count; index++)
            {
                Profile current = queue[index];
                if (current.TryGetEntry(glyphKey, out Entry entry))
                {
                    return entry;
                }

                string[] fallbackIds = current.FallbackProfileIds;
                if (fallbackIds == null)
                {
                    continue;
                }

                for (int i = 0; i < fallbackIds.Length; i++)
                {
                    string fallbackId = fallbackIds[i];
                    if (string.IsNullOrWhiteSpace(fallbackId) || ContainsId(visited, fallbackId))
                    {
                        continue;
                    }

                    if (profilesById.TryGetValue(fallbackId, out Profile fallbackProfile))
                    {
                        visited.Add(fallbackId);
                        queue.Add(fallbackProfile);
                    }
                }
            }

            return null;
        }

        private static bool ContainsId(List<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void BuildCacheIfNeeded()
        {
            if (!_cacheBuilt)
            {
                BuildCache();
            }
        }

        [Serializable]
        private sealed class Profile
        {
            [SerializeField] private string id;
            [SerializeField] private string[] fallbackProfileIds = Array.Empty<string>();
            [SerializeField] private Entry[] entries = Array.Empty<Entry>();

            [NonSerialized] private Dictionary<string, Entry> _entriesByGlyphKey;

            public string Id => id;
            public string[] FallbackProfileIds => fallbackProfileIds;

            public void BuildCache()
            {
                if (_entriesByGlyphKey == null)
                {
                    _entriesByGlyphKey = new Dictionary<string, Entry>(
                        entries != null ? Mathf.Max(8, entries.Length * 2) : 8,
                        StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    _entriesByGlyphKey.Clear();
                }

                int count = entries != null ? entries.Length : 0;
                for (int i = 0; i < count; i++)
                {
                    Entry entry = entries[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    entry.BuildCache();
                    RegisterEntry(entry);
                }
            }

            public bool TryGetEntry(string glyphKey, out Entry entry)
            {
                entry = null;
                return !string.IsNullOrWhiteSpace(glyphKey)
                       && _entriesByGlyphKey != null
                       && _entriesByGlyphKey.TryGetValue(glyphKey, out entry)
                       && entry != null;
            }

            public void AppendGlyphKeys(List<string> glyphKeys, HashSet<string> seenGlyphKeys)
            {
                if (_entriesByGlyphKey == null)
                {
                    return;
                }

                foreach (KeyValuePair<string, Entry> pair in _entriesByGlyphKey)
                {
                    if (seenGlyphKeys.Add(pair.Key))
                    {
                        glyphKeys.Add(pair.Key);
                    }
                }
            }

            private void RegisterEntry(Entry entry)
            {
                string[] controlPaths = entry.ControlPaths;
                int count = controlPaths != null ? controlPaths.Length : 0;
                for (int i = 0; i < count; i++)
                {
                    string glyphKey = InputGlyphPathUtility.GetGlyphKeyFromControlPath(controlPaths[i]);
                    if (string.IsNullOrWhiteSpace(glyphKey))
                    {
                        glyphKey = controlPaths[i];
                    }

                    if (!string.IsNullOrWhiteSpace(glyphKey))
                    {
                        _entriesByGlyphKey[glyphKey] = entry;
                    }
                }
            }
        }

        [Serializable]
        private sealed class Entry
        {
            [SerializeField] private string[] controlPaths = Array.Empty<string>();
            [SerializeField] private Sprite sprite;
            [SerializeField] private string tmpSpriteName;

            public string[] ControlPaths => controlPaths;
            public Sprite Sprite => sprite;
            public string ResolvedTMPName { get; private set; }

            public void BuildCache()
            {
                ResolvedTMPName = !string.IsNullOrEmpty(tmpSpriteName)
                    ? tmpSpriteName
                    : (sprite != null ? sprite.name : null);
            }
        }
    }
}
#endif
