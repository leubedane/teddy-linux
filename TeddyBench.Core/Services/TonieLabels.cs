using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TeddyBench.Core
{
    /// <summary>
    /// The Personal label of one Tag (see GLOSSARY.md). Stored in tonieLabels.json under the Tag's UID.
    /// </summary>
    public class TonieLabel
    {
        /// <summary>Audio hash of the content the label was made for (hex, upper case).</summary>
        [JsonProperty("hash")]
        public string Hash;

        [JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)]
        public string Name;

        /// <summary>PNG relative to the directory of tonieLabels.json ("customImages/UID.png"), or null.</summary>
        [JsonProperty("image", NullValueHandling = NullValueHandling.Ignore)]
        public string Image;

        [JsonProperty("notes", NullValueHandling = NullValueHandling.Ignore)]
        public string Notes;

        /// <summary>When TeddyBench last wrote content to the Tag (UTC), or null if unknown.</summary>
        [JsonProperty("lastWritten", NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? LastWritten;

        /// <summary>The user gave it a name, image or notes (a record may also only remember <see cref="LastWritten"/>).</summary>
        [JsonIgnore]
        public bool HasContent => !string.IsNullOrEmpty(Name) || !string.IsNullOrEmpty(Image) || !string.IsNullOrEmpty(Notes);

        public TonieLabel Clone() => (TonieLabel)MemberwiseClone();
    }

    /// <summary>
    /// Personal labels keyed by Tag UID (tonieLabels.json), with their images in customImages/.
    /// Names from the old hash-keyed customTonies.json are migrated when a Tag with that content shows up;
    /// that file itself is never written (see docs/adr/0001). Thread safe; all returned labels are copies.
    /// </summary>
    public class TonieLabels
    {
        public const string ImageDirectoryName = "customImages";

        private readonly object Lock = new object();
        private readonly string JsonFile;
        private readonly Func<string, string> LegacyName;
        private Dictionary<string, TonieLabel> Labels;

        /// <summary>Why tonieLabels.json could not be read, or null. While set, changes are refused so the file is not overwritten.</summary>
        public Exception LoadError { get; private set; }

        /// <param name="jsonFile">tonieLabels.json; images go into customImages/ next to it.</param>
        /// <param name="legacyName">hash -> name from customTonies.json, or null.</param>
        public TonieLabels(string jsonFile, Func<string, string> legacyName = null)
        {
            JsonFile = jsonFile;
            LegacyName = legacyName ?? (hash => null);
        }

        /// <summary>The folder with tonieLabels.json and customImages/.</summary>
        public string BaseDirectory => Path.GetDirectoryName(Path.GetFullPath(JsonFile));

        /// <summary>The label of a Tag, or null.</summary>
        public TonieLabel Get(string uid)
        {
            lock (Lock)
            {
                return Find(uid)?.Clone();
            }
        }

        /// <summary>
        /// The label of a Tag holding content with <paramref name="hash"/>. A Tag without a label gets one
        /// from customTonies.json if that file has a name for the hash.
        /// </summary>
        public TonieLabel GetOrMigrate(string uid, string hash)
        {
            lock (Lock)
            {
                TonieLabel label = Find(uid);
                if (label == null && hash != null && LoadError == null)
                {
                    string name = LegacyName(hash);
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        label = new TonieLabel { Hash = hash, Name = name.Trim() };
                        All[Key(uid)] = label;
                        Save();
                    }
                }
                return label?.Clone();
            }
        }

        /// <summary>Labels with content of other Tags that were made for the same audio hash.</summary>
        public List<KeyValuePair<string, TonieLabel>> FindByHash(string hash, string exceptUid = null)
        {
            lock (Lock)
            {
                return All
                    .Where(p => p.Value.HasContent && p.Value.Hash == hash && p.Key != Key(exceptUid ?? ""))
                    .OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new KeyValuePair<string, TonieLabel>(p.Key, p.Value.Clone()))
                    .ToList();
            }
        }

        /// <summary>Full path of a label's image, or null if it has none.</summary>
        public string GetImagePath(TonieLabel label)
        {
            return string.IsNullOrEmpty(label?.Image) ? null : Path.Combine(BaseDirectory, label.Image);
        }

        /// <summary>
        /// Sets name and notes of a Tag's label and marks it as made for <paramref name="hash"/> (which also
        /// confirms a content change). <paramref name="png"/> replaces the image, <paramref name="clearImage"/> removes it.
        /// </summary>
        public void Set(string uid, string hash, string name, string notes, byte[] png = null, bool clearImage = false)
        {
            lock (Lock)
            {
                TonieLabel label = Find(uid) ?? new TonieLabel();
                label.Hash = hash;
                label.Name = Clean(name);
                label.Notes = Clean(notes);

                if (png != null)
                {
                    string relative = ImageDirectoryName + "/" + Key(uid) + ".png";
                    string path = Path.Combine(BaseDirectory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, png);
                    label.Image = relative;
                }
                else if (clearImage)
                {
                    DeleteImage(label);
                    label.Image = null;
                }

                All[Key(uid)] = label;
                Save();
            }
        }

        /// <summary>TeddyBench wrote new content to a Tag: remembers its hash and the time, and keeps the label.</summary>
        public void ContentWritten(string uid, string hash, DateTime? whenUtc = null)
        {
            lock (Lock)
            {
                TonieLabel label = Find(uid) ?? new TonieLabel();
                label.Hash = hash;
                label.LastWritten = whenUtc ?? DateTime.UtcNow;
                All[Key(uid)] = label;
                Save();
            }
        }

        /// <summary>A Tonie moved to another Tag: its label goes along and replaces a label the new Tag may have had.</summary>
        public void Move(string oldUid, string newUid)
        {
            lock (Lock)
            {
                TonieLabel label = Find(oldUid);
                if (label == null || Key(oldUid) == Key(newUid))
                {
                    return;
                }

                TonieLabel replaced = Find(newUid);
                if (replaced != null)
                {
                    DeleteImage(replaced);
                }

                if (!string.IsNullOrEmpty(label.Image))
                {
                    string relative = ImageDirectoryName + "/" + Key(newUid) + ".png";
                    string oldPath = GetImagePath(label);
                    string newPath = Path.Combine(BaseDirectory, relative);
                    if (File.Exists(oldPath))
                    {
                        MoveOver(oldPath, newPath);
                    }
                    label.Image = relative;
                }

                All.Remove(Key(oldUid));
                All[Key(newUid)] = label;
                Save();
            }
        }

        /// <summary>Removes a Tag's label and deletes its image.</summary>
        public void Remove(string uid)
        {
            lock (Lock)
            {
                TonieLabel label = Find(uid);
                if (label == null)
                {
                    return;
                }
                DeleteImage(label);
                All.Remove(Key(uid));
                Save();
            }
        }

        private Dictionary<string, TonieLabel> All
        {
            get
            {
                if (Labels == null)
                {
                    Labels = Read();
                }
                return Labels;
            }
        }

        private TonieLabel Find(string uid)
        {
            return uid != null && All.TryGetValue(Key(uid), out TonieLabel label) ? label : null;
        }

        private static string Key(string uid) => uid.Trim().ToUpperInvariant();

        private static string Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void DeleteImage(TonieLabel label)
        {
            string path = GetImagePath(label);
            if (path != null && File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private Dictionary<string, TonieLabel> Read()
        {
            if (!File.Exists(JsonFile))
            {
                return new Dictionary<string, TonieLabel>();
            }

            try
            {
                var read = JsonConvert.DeserializeObject<Dictionary<string, TonieLabel>>(File.ReadAllText(JsonFile)) ?? new Dictionary<string, TonieLabel>();
                return read.Where(p => p.Value != null).ToDictionary(p => Key(p.Key), p => p.Value);
            }
            catch (Exception ex)
            {
                LoadError = ex;
                return new Dictionary<string, TonieLabel>();
            }
        }

        private void Save()
        {
            if (LoadError != null)
            {
                /* an unreadable file must not be replaced by an empty one */
                throw new IOException("'" + JsonFile + "' could not be read (" + LoadError.Message + "), so it is not changed. Please fix or remove it.", LoadError);
            }

            string temp = JsonFile + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(All, Formatting.Indented));
            MoveOver(temp, JsonFile);
        }

        /* File.Move cannot overwrite on netstandard2.0 */
        private static void MoveOver(string source, string target)
        {
            if (File.Exists(target))
            {
                File.Replace(source, target, null);
            }
            else
            {
                File.Move(source, target);
            }
        }
    }
}
