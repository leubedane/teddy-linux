using CommunityToolkit.Mvvm.Input;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TeddyBench.Avalonia.Services;
using TeddyBench.Core;
using TeddyBench.Core.Tracks;
using TonieFile;

namespace TeddyBench.Avalonia.ViewModels
{
    public partial class MainWindowViewModel
    {
        private bool HasSelection => SelectedItems.Count > 0;
        private bool HasSingleSelection => SelectedItems.Count == 1;
        private bool CanModifySelection => HasSelection && IsIdle;
        private bool CanModifySingle => HasSingleSelection && IsIdle;
        private bool CanAddFiles => IsCardOpen && IsIdle;
        /// <summary>Enables the Add button (its menu holds the Files/Folder commands).</summary>
        public bool CanAdd => CanAddFiles;
        private bool CanPlayStop => CanPlay && (Services.Player.IsPlaying || HasSingleSelection);

        partial void OnIsBusyChanged(bool value) => NotifySelectionCommands();
        partial void OnCurrentDirectoryChanged(string value) => NotifySelectionCommands();

        private void NotifySelectionCommands()
        {
            AddFilesCommand.NotifyCanExecuteChanged();
            AddFolderCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanAdd));
            DeleteSelectedCommand.NotifyCanExecuteChanged();
            SaveSelectedCommand.NotifyCanExecuteChanged();
            ExportSelectedCommand.NotifyCanExecuteChanged();
            ReassignSelectedCommand.NotifyCanExecuteChanged();
            ToggleLiveCommand.NotifyCanExecuteChanged();
            EditLabelCommand.NotifyCanExecuteChanged();
            RevealCommand.NotifyCanExecuteChanged();
            ReportSelectedCommand.NotifyCanExecuteChanged();
            PlayStopCommand.NotifyCanExecuteChanged();
        }

        private static bool IsAudioFile(string file) => TrackList.IsAudioFile(file);

        [RelayCommand]
        private async Task OpenDirectory()
        {
            string dir = await Dialogs.PickFolder("Open directory");
            if (dir != null)
            {
                OpenPath(dir);
            }
        }

        [RelayCommand]
        private void Exit()
        {
            RequestClose();
        }

        [RelayCommand(CanExecute = nameof(CanAddFiles))]
        private async Task AddFiles()
        {
            string[] files = await Dialogs.PickFiles("Add files", true);
            if (files != null && files.Length > 0)
            {
                await AddFilesAsync(files, AskAudioId);
            }
        }

        [RelayCommand(CanExecute = nameof(CanAddFiles))]
        private async Task AddFolder()
        {
            string folder = await Dialogs.PickFolder("Add folder");
            if (folder != null)
            {
                await AddFilesAsync(new[] { folder }, AskAudioId);
            }
        }

        /// <summary>Files and folders dropped onto the window.</summary>
        public async Task DropFiles(string[] files)
        {
            if (files == null || files.Length == 0 || !CanAddFiles)
            {
                if (!IsCardOpen)
                {
                    await Dialogs.ShowMessage("Please open the SD card (or a directory) first.", "Add file...");
                }
                return;
            }
            await AddFilesAsync(files, AskAudioId);
        }

        private async Task<uint> AskAudioId()
        {
            if (!await Dialogs.AskYesNo("Do you want to set a specific Audio-ID? If you don't know, just say 'No'.", "Set specific Audio ID"))
            {
                return uint.MaxValue;
            }

            uint? id = await Dialogs.AskAudioId(CardContent.NewCustomAudioId().ToString("X8"));
            return id ?? uint.MaxValue;
        }

        /// <summary>
        /// A single file is encoded (MP3/Ogg) or copied (tonie file) directly. Folders or several files go to the
        /// Sort tracks dialog first. Then the audio ID and the tag UID are asked for, and all tracks become one tonie.
        /// </summary>
        /// <param name="askAudioId">Asks for the audio ID; null uses a new custom ID without asking.</param>
        internal async Task AddFilesAsync(string[] paths, Func<Task<uint>> askAudioId = null)
        {
            askAudioId = askAudioId ?? (() => Task.FromResult(uint.MaxValue));

            if (paths.Length == 1 && File.Exists(paths[0]))
            {
                await AddSingleFile(paths[0], await askAudioId());
                return;
            }

            var tracks = new TrackList();
            var added = tracks.Add(paths);
            if (tracks.Tracks.Count == 0)
            {
                string text = added.EmptyFolders.Count > 0 && added.Skipped == 0
                    ? "No MP3/Ogg files found in " + string.Join(", ", added.EmptyFolders) + "."
                    : "Please select MP3/Ogg files only.";
                await Dialogs.ShowMessage(text, "Add file...");
                return;
            }

            string[] sorted = await Dialogs.SortTracks(tracks, SkippedNote(added));
            if (sorted == null || sorted.Length == 0)
            {
                return;
            }

            uint id = await askAudioId();
            string uid = await Dialogs.AskUid(RfidReader);
            if (uid == null)
            {
                return;
            }
            await EncodeFiles(uid, sorted, id);
        }

        /// <summary>The Sort tracks dialog's note about what was left out; null if nothing.</summary>
        internal static string SkippedNote(TrackAddResult result)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (result.Skipped > 0)
            {
                parts.Add(result.Skipped + (result.Skipped == 1 ? " file" : " files") + " skipped (not MP3/Ogg or already added)");
            }
            if (result.EmptyFolders.Count > 0)
            {
                parts.Add("no MP3/Ogg files in " + string.Join(", ", result.EmptyFolders.Select(Path.GetFileName)));
            }
            return parts.Count == 0 ? null : string.Join("; ", parts) + ".";
        }

        private async Task AddSingleFile(string fileName, uint id)
        {
            string uid = await Dialogs.AskUid(RfidReader);
            if (uid == null)
            {
                return;
            }

            if (IsAudioFile(fileName))
            {
                if (await Dialogs.AskYesNo("You are about to encode a single MP3/Ogg, is this right?", "Encode a file"))
                {
                    await EncodeFiles(uid, new[] { fileName }, id);
                }
                return;
            }

            bool valid;
            try
            {
                valid = TonieAudio.FromFile(fileName).FileContent.Length > 0;
            }
            catch (Exception ex)
            {
                valid = false;
            }

            if (!valid)
            {
                await Dialogs.ShowMessage("The file you have chosen is not supported.", "Add file...");
                return;
            }
            await CopyFile(uid, fileName);
        }

        private Task CopyFile(string uid, string fileName)
        {
            return RunCardOperation(card =>
            {
                string written = card.CopyTonieFile(uid, fileName);
                RecordContentWritten(uid, TonieAudio.FromFile(written, false).Header.Hash);
            }, showLog: false);
        }

        private Task EncodeFiles(string uid, string[] files, uint id)
        {
            return RunCardOperation(card =>
            {
                TonieAudio audio = CardContent.Encode(files, id, new LogEncodeCallback(this));
                card.WriteTonieFile(uid, audio.FileContent);
                RecordContentWritten(uid, audio.Header.Hash);
            }, showLog: true);
        }

        /// <summary>Runs a write operation on a worker thread, reports errors, then rescans the card.</summary>
        private async Task RunCardOperation(Action<CardContent> operation, bool showLog)
        {
            var card = new CardContent(CurrentDirectory);
            EncodeLog = "";
            IsBusy = true;
            ShowEncodeLog = showLog;

            try
            {
                await Task.Run(() => operation(card));
            }
            catch (CardOperationException ex)
            {
                await Dialogs.ShowMessage(ex.Message, ex.Title ?? "TeddyBench", true);
            }
            finally
            {
                IsBusy = false;
                ShowEncodeLog = false;
                RefreshCardContent();
            }
        }

        [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
        private bool showEncodeLog;

        internal void AppendEncodeLog(string text)
        {
            Ui.Post(() => EncodeLog += text);
        }

        /// <summary>Encoder progress as text: " File: name [....25%....50%...]".</summary>
        private class LogEncodeCallback : TonieAudio.EncodeCallback
        {
            private readonly MainWindowViewModel Owner;
            private int LastPct = 0;

            public LogEncodeCallback(MainWindowViewModel owner)
            {
                Owner = owner;
            }

            public override void FileStart(int track, string sourceFile)
            {
                ParseName(track, sourceFile);
                Owner.AppendEncodeLog(" Track " + track.ToString().PadLeft(3) + " - " + ShortName + "  [");
            }

            public override void FileDone() => Owner.AppendEncodeLog("]" + Environment.NewLine);
            public override void FileFailed(string message) => Owner.AppendEncodeLog("] FAILED: " + message + Environment.NewLine);
            public override void Failed(string message) => Owner.AppendEncodeLog("] FAILED: " + message + Environment.NewLine);
            public override void Warning(string message) => Owner.AppendEncodeLog(Environment.NewLine + "Warning: " + message + Environment.NewLine);

            public override void Progress(decimal pct)
            {
                int now = (int)(pct * 20);
                if (now == LastPct)
                {
                    return;
                }
                LastPct = now;
                if (now % 5 == 0)
                {
                    if (now != 20)
                    {
                        Owner.AppendEncodeLog((now * 5) + "%");
                    }
                }
                else
                {
                    Owner.AppendEncodeLog(".");
                }
            }
        }

        [RelayCommand(CanExecute = nameof(CanModifySelection))]
        private async Task DeleteSelected()
        {
            var items = SelectedItems.ToList();
            bool deleteAll = false;

            if (items.Count > 1)
            {
                bool? answer = await Dialogs.AskYesNoCancel("Delete all selected files?", "Delete files?");
                if (answer == null)
                {
                    return;
                }
                deleteAll = answer.Value;
            }

            StopAnalyzeThread();
            try
            {
                foreach (var item in items)
                {
                    if (!deleteAll && !await Dialogs.AskYesNo("Delete '" + item.Text + "'?", "Delete files?"))
                    {
                        continue;
                    }

                    try
                    {
                        CardContent.Delete(item.Entry);
                    }
                    catch (CardOperationException ex)
                    {
                        await Dialogs.ShowMessage(ex.Message, "Delete files", true);
                        return;
                    }
                }
            }
            finally
            {
                RefreshCardContent();
            }
        }

        [RelayCommand(CanExecute = nameof(CanModifySelection))]
        private async Task SaveSelected()
        {
            var items = SelectedItems.ToList();

            bool? createDirs = await Dialogs.AskYesNoCancel("Create directories for selected file(s)?", "Save audio content");
            if (createDirs == null)
            {
                return;
            }

            string outputLocation = await Dialogs.PickFolder("Save audio content to");
            if (outputLocation == null)
            {
                return;
            }

            await Dialogs.ShowMessage("You are about to export audio content of the tonie files on your SD card. " +
                "Please *do not* share these files as they could contain information which can be used to identify your tonie ID. " +
                "Also be aware that sharing these files is most likely illegal in your country.", "Legal information");

            IsBusy = true;
            try
            {
                foreach (var item in items)
                {
                    await Task.Run(() => CardContent.SaveAudio(item.Entry, outputLocation, createDirs.Value, Services.Database, Services.Version));
                }
            }
            catch (CardOperationException ex)
            {
                await Dialogs.ShowMessage(ex.Message, "Save audio content", true);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task ExportSelected()
        {
            var items = SelectedItems.ToList();
            string outputLocation = await Dialogs.PickFolder("Export tonie files to");
            if (outputLocation == null)
            {
                return;
            }

            foreach (var item in items)
            {
                try
                {
                    CardContent.Export(item.Entry, outputLocation);
                }
                catch (CardOperationException ex)
                {
                    await Dialogs.ShowMessage(ex.Message, "Export", true);
                    return;
                }
            }
        }

        [RelayCommand(CanExecute = nameof(CanModifySingle))]
        private async Task ReassignSelected()
        {
            var item = SelectedItems[0];
            var fi = new FileInfo(item.Entry.FileName);
            string oldUid = TonieTools.ReverseUid(fi.Directory.Name + fi.Name);

            string uid = await Dialogs.AskUid(RfidReader, oldUid);
            if (uid == null)
            {
                return;
            }

            try
            {
                ReassignResult moved = new CardContent(CurrentDirectory).Reassign(item.Entry, uid);
                if (moved != ReassignResult.Unchanged)
                {
                    MoveLabel(oldUid, uid);
                }
                switch (moved)
                {
                    case ReassignResult.Unchanged:
                        return;
                    case ReassignResult.MovedOldDirectoryKept:
                        await Dialogs.ShowMessage("Success. Will not delete directory '" + fi.Directory.FullName + "' as it is not empty.", "Successfully re-assigned UID");
                        break;
                }
            }
            catch (CardOperationException ex)
            {
                await Dialogs.ShowMessage(ex.Message, ex.Title ?? "Re-assigning UID failed", true);
                return;
            }

            RefreshCardContent();
        }

        private void MoveLabel(string oldUid, string newUid)
        {
            try
            {
                Services.Labels?.Move(oldUid, newUid);
            }
            catch (Exception ex)
            {
                Logger.Log(Logger.eLogLevel.Error, "Failed to move the label of " + oldUid + " to " + newUid + ": " + ex.Message);
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task ToggleLive()
        {
            bool unhideAll = SelectedItems.Count > 1;

            try
            {
                foreach (var item in SelectedItems.ToList())
                {
                    bool live = PlatformServices.LiveFlag.IsLive(item.Entry.FileName);
                    PlatformServices.LiveFlag.SetLive(item.Entry.FileName, !(unhideAll || live));
                }
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessage("Failed to change the live flag: " + ex.Message, "Toggle live flag", true);
            }

            /* the flag is part of the displayed name: identify again */
            foreach (var item in SelectedItems.ToList())
            {
                ResolveItem(item);
            }
        }

        /// <summary>Name, image and notes of the selected Tonie's Tag (its Personal label).</summary>
        [RelayCommand(CanExecute = nameof(HasSingleSelection))]
        private async Task EditLabel()
        {
            const string title = "Edit label";
            var item = SelectedItems[0];
            if (item.Entry.Hash == null)
            {
                await Dialogs.ShowMessage("This file was not analyzed yet, please try again in a moment.", title);
                return;
            }
            if (!item.Entry.OnCard)
            {
                await Dialogs.ShowMessage("Labels belong to a tag, but this is an exported file, not a tonie on the SD card.", title);
                return;
            }

            string uid = item.Entry.Uid;
            string hash = item.Entry.Hash;
            TonieLabels labels = Services.Labels;
            TonieLabel label = labels.Get(uid);
            bool hasLabel = label != null && label.HasContent;
            string ownImage = labels.GetImagePath(label);

            var request = new LabelEditRequest
            {
                Uid = uid,
                Name = label?.Name,
                NamePlaceholder = item.IsCustom ? "Unnamed Teddy" : item.Entry.Info?.Title,
                Notes = label?.Notes,
                ImagePath = ownImage,
                CanRemove = hasLabel,
                ContentChanged = hasLabel && label.Hash != hash
            };

            if (!hasLabel)
            {
                var same = labels.FindByHash(hash, uid).FirstOrDefault();
                if (same.Value != null &&
                    await Dialogs.AskYesNo("Tag " + same.Key + " holds the same content and is labelled '" + (same.Value.Name ?? "(no name)") + "'. Copy its label?", "Copy label"))
                {
                    request.Name = same.Value.Name;
                    request.Notes = same.Value.Notes;
                    request.ImagePath = labels.GetImagePath(same.Value);
                }
            }

            LabelEditResult result = await Dialogs.EditLabel(request);
            if (result == null)
            {
                return;
            }

            try
            {
                if (result.Remove)
                {
                    labels.Remove(uid);
                }
                else
                {
                    byte[] png = null;
                    bool imageChanged = result.ImagePath != ownImage;
                    if (imageChanged && result.ImagePath != null)
                    {
                        png = Covers.ToLabelPng(result.ImagePath);
                        if (png == null)
                        {
                            await Dialogs.ShowMessage("'" + result.ImagePath + "' is not an image TeddyBench can read.", title, true);
                            return;
                        }
                    }
                    labels.Set(uid, hash, result.Name, result.Notes, png, clearImage: imageChanged && result.ImagePath == null);
                }
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessage("Failed to save the label: " + ex.Message, title, true);
                return;
            }

            ResolveItem(item);
        }

        /// <summary>TeddyBench wrote new content to a Tag: its label stays and is marked as made for that content.</summary>
        private void RecordContentWritten(string uid, byte[] hash)
        {
            try
            {
                Services.Labels?.ContentWritten(uid, BitConverter.ToString(hash).Replace("-", ""));
            }
            catch (Exception ex)
            {
                Logger.Log(Logger.eLogLevel.Error, "Failed to update the label of " + uid + ": " + ex.Message);
            }
        }

        [RelayCommand(CanExecute = nameof(HasSingleSelection))]
        private async Task Reveal()
        {
            try
            {
                PlatformServices.Shell.RevealFile(SelectedItems[0].Entry.FileName);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessage("Could not open the file manager: " + ex.Message, "Show in file manager", true);
            }
        }

        [RelayCommand(CanExecute = nameof(CanPlayStop))]
        private void PlayStop()
        {
            PlayStopCore();
            PlayStopCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Opens the folder with tonieLabels.json and the label images, e.g. for a backup.</summary>
        [RelayCommand]
        private async Task ShowLabelsFolder()
        {
            try
            {
                string folder = Services.Labels.BaseDirectory;
                Directory.CreateDirectory(folder);
                PlatformServices.Shell.OpenFolder(folder);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessage("Could not open the file manager: " + ex.Message, "Show labels folder", true);
            }
        }

        [RelayCommand]
        private void DownloadJsonNow()
        {
            new SafeThread(() => LoadJson(true), "JSON Downloader").Start();
        }

        [RelayCommand]
        private Task About()
        {
            return Dialogs.ShowAbout(Services.Version);
        }
    }
}
