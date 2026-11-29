using System;
using System.Collections.Generic;
using System.IO;
using TonieFile;

namespace TeddyBench.Core
{
    public enum TonieKind
    {
        /// <summary>Not in tonies.json and not recognizable as custom.</summary>
        Unknown,
        /// <summary>Custom tonie: labelled or named by the user, or audio ID below 0x50000000.</summary>
        Custom,
        /// <summary>Official tonie found in tonies.json.</summary>
        Known
    }

    /// <summary>How a tonie file should be presented.</summary>
    public class TonieResolution
    {
        public TonieKind Kind;
        /// <summary>Text for the list ("[live] " prefixed if live).</summary>
        public string DisplayText;
        public string ToolTip;
        /// <summary>Picture URL from tonies.json (Known only).</summary>
        public string PicUrl;
        /// <summary>Image key: "unknown", "custom" or the audio hash for known tonies.</summary>
        public string ImageKey;
        /// <summary>The entry was recognized (known or custom), the view should refresh it even if the text looks unchanged.</summary>
        public bool Recognized;
        /// <summary>The Tag's Personal label (a copy), or null.</summary>
        public TonieLabel Label;
        /// <summary>Full path of the label's image (overrides <see cref="PicUrl"/>), or null.</summary>
        public string LabelImage;
        /// <summary>The Tag holds other content than the label was made for.</summary>
        public bool ContentChanged;
    }

    /// <summary>Identifies tonie files using the database. Fills Hash/Info/AudioId of the <see cref="CardEntry"/>.</summary>
    public static class TonieResolver
    {
        public const string ImageUnknown = "unknown";
        public const string ImageCustom = "custom";

        public const string ContentChangedPrefix = "[content changed] ";

        /// <param name="labels">Personal labels, looked up for files on the card only; null for none.</param>
        public static TonieResolution Resolve(CardEntry entry, TonieAudio header, TonieDatabase database, bool live, TonieLabels labels = null)
        {
            var result = new TonieResolution();
            string hash = BitConverter.ToString(header.Header.Hash).Replace("-", "");
            string tonieName = "[" + entry.Uid + "]" + Environment.NewLine + "(unknown: " + header.Header.AudioId.ToString("X8") + ")";

            TonieLabel label = entry.OnCard ? labels?.GetOrMigrate(entry.Uid, hash) : null;
            if (label != null && label.HasContent)
            {
                result.Label = label;
                result.LabelImage = labels.GetImagePath(label);
                result.ContentChanged = label.Hash != hash;
            }
            /* exported files have no Tag: they keep the old hash-keyed names */
            string customName = result.Label != null ? result.Label.Name : entry.OnCard && labels != null ? null : database.GetCustomName(hash);
            TonieTools.TonieData info = database.Find(hash);

            if (info != null)
            {
                Logger.Log(Logger.eLogLevel.DebugVerbose, "     Found");
                entry.Info = info;
                tonieName = info.Title;

                if (!string.IsNullOrEmpty(info.Model))
                {
                    tonieName = info.Model + " - " + tonieName;
                }
                if (customName != null)
                {
                    Logger.Log(Logger.eLogLevel.DebugVerbose, "     known tonie, overriding name");
                    tonieName = customName;
                }
                result.Kind = TonieKind.Known;
                result.PicUrl = info.Pic;
                result.ImageKey = hash;
                result.Recognized = true;
            }
            else
            {
                entry.Info = new TonieTools.TonieData();
                result.ImageKey = ImageUnknown;
                result.Kind = TonieKind.Unknown;

                if (customName != null || result.Label != null)
                {
                    Logger.Log(Logger.eLogLevel.DebugVerbose, "     known custom tonie");
                    tonieName = customName ?? (header.Header.AudioId < 0x50000000 ? "Unnamed Teddy - " : "") + tonieName;
                    entry.Info.Title = customName ?? "Unnamed Teddy";
                    result.Kind = TonieKind.Custom;
                    result.ImageKey = ImageCustom;
                    result.Recognized = true;
                }
                else if (header.Header.AudioId < 0x50000000)
                {
                    Logger.Log(Logger.eLogLevel.DebugVerbose, "     unknown custom tonie");
                    tonieName = "Unnamed Teddy - " + tonieName;
                    entry.Info.Title = "Unnamed Teddy";
                    result.Kind = TonieKind.Custom;
                    result.ImageKey = ImageCustom;
                    result.Recognized = true;
                }
                else
                {
                    Logger.Log(Logger.eLogLevel.DebugVerbose, "     Not found -> unknown");
                }
            }

            entry.Hash = hash;
            entry.AudioId = header.Header.AudioId;

            result.DisplayText = (live ? "[live] " : "") + (result.ContentChanged ? ContentChangedPrefix : "") + tonieName;
            result.ToolTip =
                "File:     " + entry.FileName + Environment.NewLine +
                "Name:     " + (customName ?? entry.Info.Title) + Environment.NewLine +
                "UID:      " + entry.Uid + Environment.NewLine +
                "Date:     " + entry.FileInfo.CreationTime + Environment.NewLine +
                "AudioID:  0x" + entry.AudioId.ToString("X8") + Environment.NewLine +
                "Chapters: " + header.Header.AudioChapters.Length + Environment.NewLine;

            if (result.Label != null)
            {
                if (label.LastWritten != null)
                {
                    result.ToolTip += "Written:  " + label.LastWritten.Value.ToLocalTime() + Environment.NewLine;
                }
                if (label.Notes != null)
                {
                    result.ToolTip += "Notes:    " + label.Notes + Environment.NewLine;
                }
                if (result.ContentChanged)
                {
                    result.ToolTip += "The content changed since this label was made. Edit the label to confirm it." + Environment.NewLine;
                }
            }

            return result;
        }
    }

    /// <summary>Caches parsed tonie headers per file until the file changes.</summary>
    public class TonieFileCache
    {
        private readonly Dictionary<string, Tuple<TonieAudio, DateTime>> Cache = new Dictionary<string, Tuple<TonieAudio, DateTime>>();

        /// <summary>Header only (no audio data) of a tonie file.</summary>
        public TonieAudio GetHeader(string fileName)
        {
            DateTime lastWrite = new FileInfo(fileName).LastWriteTime;

            lock (Cache)
            {
                if (Cache.TryGetValue(fileName, out var cached) && cached.Item2 == lastWrite)
                {
                    return cached.Item1;
                }
            }

            TonieAudio file = TonieAudio.FromFile(fileName, false);

            lock (Cache)
            {
                Cache[fileName] = new Tuple<TonieAudio, DateTime>(file, lastWrite);
            }
            return file;
        }
    }
}
