using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System;
using System.Linq;
using TeddyBench.Avalonia.Services;

namespace TeddyBench.Avalonia.Views.Dialogs
{
    /// <summary>Edits a Tag's Personal label: name, image (with preview) and notes, or removes it.</summary>
    public class LabelDialog : DialogBase
    {
        public const int PreviewSize = 128;

        private readonly TextBox NameBox;
        private readonly TextBox NotesBox;
        private readonly Image Preview;
        private readonly TextBlock NoImage;
        private readonly Button ClearButton;
        private string ImagePath;

        /// <summary>The answer, or null if cancelled.</summary>
        public LabelEditResult Result { get; private set; }

        public LabelDialog(LabelEditRequest request) : base("Edit label")
        {
            NameBox = new TextBox { Text = request.Name ?? "", Watermark = request.NamePlaceholder, MinWidth = 300 };
            NotesBox = new TextBox { Text = request.Notes ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, MinWidth = 300 };
            Preview = new Image { Width = PreviewSize, Height = PreviewSize, Stretch = Stretch.Uniform };
            NoImage = new TextBlock { Text = "No image", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 };
            ClearButton = MakeButton("Clear", () => ShowImage(null));

            var imageBox = new Border
            {
                Width = PreviewSize + 8,
                Height = PreviewSize + 8,
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Gray,
                CornerRadius = new CornerRadius(4),
                Child = new Panel { Children = { NoImage, Preview } }
            };
            var imageButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            imageButtons.Children.Add(MakeButton("Choose…", ChooseImage));
            imageButtons.Children.Add(ClearButton);
            foreach (var b in imageButtons.Children.OfType<Button>())
            {
                b.MinWidth = 0;
            }
            var imageColumn = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            imageColumn.Children.Add(imageBox);
            imageColumn.Children.Add(imageButtons);

            var fields = new StackPanel { Spacing = 6 };
            fields.Children.Add(Text("Name"));
            fields.Children.Add(NameBox);
            fields.Children.Add(new TextBlock { Text = "Notes", Margin = new Thickness(0, 6, 0, 0) });
            fields.Children.Add(NotesBox);

            var columns = new DockPanel();
            DockPanel.SetDock(imageColumn, Dock.Left);
            columns.Children.Add(imageColumn);
            columns.Children.Add(fields);

            var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
            panel.Children.Add(Text("Label of tag " + request.Uid + ". It is kept by TeddyBench, not on the tag."));
            if (request.ContentChanged)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "⚠ The content on this tag changed since the label was made. Saving confirms the label for the new content.",
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 520,
                    Foreground = Brushes.DarkOrange
                });
            }
            panel.Children.Add(columns);

            var buttons = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (request.CanRemove)
            {
                var remove = MakeButton("Remove label", () => Finish(new LabelEditResult { Remove = true }));
                DockPanel.SetDock(remove, Dock.Left);
                buttons.Children.Add(remove);
            }
            var row = ButtonRow(MakeButton("Save", Save, isDefault: true), MakeButton("Cancel", Close, isCancel: true));
            row.Margin = new Thickness(0);
            buttons.Children.Add(row);
            panel.Children.Add(buttons);
            Content = panel;

            ShowImage(request.ImagePath);
            Opened += (s, e) => NameBox.Focus();
        }

        private async void ChooseImage()
        {
            string[] files = await DialogService.PickFiles(this, "Choose image", false, "Images", "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp");
            if (files != null && files.Length > 0)
            {
                ShowImage(files[0]);
            }
        }

        private void ShowImage(string path)
        {
            Bitmap bitmap = null;
            if (path != null)
            {
                try
                {
                    using (var stream = System.IO.File.OpenRead(path))
                    {
                        bitmap = Bitmap.DecodeToWidth(stream, PreviewSize * 2, BitmapInterpolationMode.HighQuality);
                    }
                }
                catch (Exception)
                {
                    NoImage.Text = "Not an image";
                    path = null;
                }
            }
            else
            {
                NoImage.Text = "No image";
            }

            ImagePath = path;
            Preview.Source = bitmap;
            NoImage.IsVisible = bitmap == null;
            ClearButton.IsEnabled = path != null;
        }

        private void Save()
        {
            Finish(new LabelEditResult { Name = NameBox.Text, Notes = NotesBox.Text, ImagePath = ImagePath });
        }

        private void Finish(LabelEditResult result)
        {
            Result = result;
            Close();
        }
    }
}
