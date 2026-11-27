using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KOBELBONJOUR
{
    public partial class MainWindow : Window
    {
        private static readonly StringComparer Names = StringComparer.CurrentCultureIgnoreCase;
        private static readonly HashSet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".wma", ".m4a", ".aac", ".aif", ".aiff", ".flac", ".ogg"
        };

        public sealed class LibraryFolder
        {
            public string Path { get; set; }
            public string Name { get; set; }
        }

        public sealed class SoundLibrary
        {
            public List<LibraryFolder> Folders { get; set; } = new List<LibraryFolder>();
            public Dictionary<string, string[]> Tags { get; set; } = new Dictionary<string, string[]>();
            public Dictionary<string, string> TagColors { get; set; } = new Dictionary<string, string>();
            public List<string> Favorites { get; set; } = new List<string>();
        }

        private sealed class LibrarySound
        {
            public LibraryFolder Folder { get; set; }
            public Sound Clip { get; set; }
        }

        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private readonly List<LibrarySound> sounds = new List<LibrarySound>();
        private readonly LibraryFolder allFolders = new LibraryFolder { Name = "Tous les dossiers" };
        private readonly List<string> unavailableFolders = new List<string>();
        private readonly SoundLibrary library;

        public MainWindow()
        {
            InitializeComponent();
            InitializePlayback();
            var settings = Properties.Settings.Default;
            if (!TryApplyBackground(settings.CustomBackground))
                custom_background.Background = null;
            library = string.IsNullOrEmpty(settings.SoundLibrary)
                ? new SoundLibrary()
                : serializer.Deserialize<SoundLibrary>(settings.SoundLibrary);
            library.TagColors = new Dictionary<string, string>(library.TagColors, Names);
            if (string.IsNullOrEmpty(settings.SoundLibrary) && !string.IsNullOrEmpty(settings.SoundFolder))
            {
                library.Folders.Add(new LibraryFolder
                {
                    Path = settings.SoundFolder,
                    Name = GetFolderName(settings.SoundFolder)
                });
                SaveLibrary();
            }

            foreach (LibraryFolder folder in library.Folders)
                ScanFolder(folder);

            RefreshFilters();
            folder_filter.SelectionChanged += (_, __) => RenderSounds();
            tag_filter.SelectionChanged += (_, __) => RenderSounds();
            sort_order.SelectionChanged += (_, __) => RenderSounds();
            sound_search.TextChanged += (_, __) => RenderSounds();
            favorites_only.Checked += (_, __) => RenderSounds();
            favorites_only.Unchecked += (_, __) => RenderSounds();
        }

        private static string GetFolderName(string path)
        {
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            return string.IsNullOrEmpty(name) ? path : name;
        }

        private bool ScanFolder(LibraryFolder folder)
        {
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories)
                    .Where(file => AudioExtensions.Contains(Path.GetExtension(file)))
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (!unavailableFolders.Contains(folder.Path))
                    unavailableFolders.Add(folder.Path);
                return false;
            }

            unavailableFolders.Remove(folder.Path);
            foreach (string file in files)
            {
                sounds.Add(new LibrarySound
                {
                    Folder = folder,
                    Clip = new Sound(Path.GetFileNameWithoutExtension(file), file)
                });
            }
            return true;
        }

        private void SaveLibrary()
        {
            var settings = Properties.Settings.Default;
            settings.SoundLibrary = serializer.Serialize(library);
            settings.Save();
        }

        private string[] GetTags(LibrarySound sound)
        {
            return library.Tags.TryGetValue(sound.Clip.GetPath(), out string[] tags)
                ? tags : Array.Empty<string>();
        }

        private void RefreshFilters()
        {
            LibraryFolder selectedFolder = folder_filter.SelectedItem as LibraryFolder;
            string selectedTag = tag_filter.SelectedIndex > 0 ? tag_filter.SelectedItem as string : null;
            folder_filter.ItemsSource = new[] { allFolders }.Concat(library.Folders.OrderBy(folder => folder.Name, Names)).ToList();
            folder_filter.SelectedItem = selectedFolder ?? allFolders;

            var tags = sounds.SelectMany(GetTags).Distinct(Names).OrderBy(tag => tag, Names).ToList();
            tag_filter.ItemsSource = new[] { "Tous les tags" }.Concat(tags).ToList();
            tag_filter.SelectedIndex = selectedTag == null ? 0 : tags.FindIndex(tag => Names.Equals(tag, selectedTag)) + 1;
            RenderSounds();
        }

        private void RenderSounds()
        {
            LibraryFolder folder = folder_filter.SelectedItem as LibraryFolder;
            string tag = tag_filter.SelectedIndex > 0 ? tag_filter.SelectedItem as string : null;
            rename_folder.IsEnabled = folder != null && folder != allFolders;
            string[] words = sound_search.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            IEnumerable<LibrarySound> visible = sounds.Where(sound =>
                (folder == null || folder == allFolders || sound.Folder == folder)
                && (tag == null || GetTags(sound).Contains(tag, Names))
                && (favorites_only.IsChecked != true || IsFavorite(sound))
                && MatchesSearch(sound, words));

            IOrderedEnumerable<LibrarySound> ordered;
            switch (sort_order.SelectedIndex)
            {
                case 1:
                    ordered = visible.OrderBy(sound => sound.Folder.Name, Names);
                    break;
                case 2:
                    ordered = visible.OrderBy(sound => string.Join(", ", GetTags(sound)), Names);
                    break;
                case 3:
                    ordered = visible.OrderBy(sound => sound.Folder.Name, Names)
                        .ThenBy(sound => string.Join(", ", GetTags(sound)), Names);
                    break;
                default:
                    ordered = visible.OrderBy(sound => sound.Clip.GetName(), Names);
                    break;
            }

            visibleTracks = ordered.ThenBy(sound => sound.Clip.GetName(), Names).ToList();
            list_buttons.Children.Clear();
            foreach (LibrarySound sound in visibleTracks)
                AddSoundButton(sound);
            UpdatePlaybackButtons();

            int count = list_buttons.Children.Count;
            folder_status.Text = library.Folders.Count == 0
                ? "Ajoute un dossier pour afficher ses sons."
                : count == 0 ? "Aucun son à afficher." : $"{count} son(s) · Clic droit pour les favoris et les tags.";
            if (unavailableFolders.Count > 0)
                folder_status.Text = $"{unavailableFolders.Count} dossier(s) inaccessible(s) · {folder_status.Text}";
            folder_status.ToolTip = unavailableFolders.Count > 0 ? string.Join(Environment.NewLine, unavailableFolders) : null;
        }

        private bool MatchesSearch(LibrarySound sound, string[] words)
        {
            string text = string.Join(" ", new[] { sound.Clip.GetName(), sound.Folder.Name }.Concat(GetTags(sound)));
            return words.All(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        private bool IsFavorite(LibrarySound sound) =>
            library.Favorites.Contains(sound.Clip.GetPath(), StringComparer.OrdinalIgnoreCase);

        private void ToggleFavorite(LibrarySound sound)
        {
            string path = sound.Clip.GetPath();
            if (IsFavorite(sound))
                library.Favorites.RemoveAll(favorite => StringComparer.OrdinalIgnoreCase.Equals(favorite, path));
            else
                library.Favorites.Add(path);
            SaveLibrary();
            RenderSounds();
        }

        private void AddSoundButton(LibrarySound sound)
        {
            bool favorite = IsFavorite(sound);
            var details = new StackPanel();
            details.Children.Add(new TextBlock
            {
                Text = favorite ? $"★ {sound.Clip.GetName()}" : sound.Clip.GetName(), TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, MaxHeight = 32
            });
            details.Children.Add(new TextBlock
            {
                Text = sound.Folder.Name,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                FontSize = 11, Opacity = 0.75, Margin = new Thickness(0, 4, 0, 0)
            });
            var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ClipToBounds = true };
            foreach (string tag in GetTags(sound))
                badges.Children.Add(CreateTagBadge(tag, library.TagColors));
            details.Children.Add(badges);

            var button = new Button
            {
                Content = details,
                Style = (Style)FindResource("SoundTile"),
                FontFamily = FontFamily,
                ToolTip = string.Join(Environment.NewLine, new[] { sound.Clip.GetPath() }.Concat(GetTags(sound))),
                Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ContextMenu = new ContextMenu { FontFamily = FontFamily }
            };
            System.Windows.Automation.AutomationProperties.SetName(button, sound.Clip.GetName());
            button.Click += (_, __) => OpenTrack(sound);

            var editTags = new MenuItem { Header = "Modifier les tags…" };
            editTags.Click += (_, __) => EditTags(sound);
            var favoriteItem = new MenuItem { Header = favorite ? "Retirer des favoris" : "Ajouter aux favoris" };
            favoriteItem.Click += (_, __) => ToggleFavorite(sound);
            button.ContextMenu.Items.Add(favoriteItem);
            button.ContextMenu.Items.Add(editTags);
            list_buttons.Children.Add(button);
        }

        private void ChooseSoundFolder(object sender, RoutedEventArgs e)
        {
            string path;
            try
            {
                path = WindowsFolderPicker.Pick(this);
            }
            catch (COMException ex)
            {
                MessageBox.Show(this, ex.Message, "Sélecteur de dossier", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (path == null)
                return;

            LibraryFolder existing = library.Folders.FirstOrDefault(folder =>
                StringComparer.OrdinalIgnoreCase.Equals(folder.Path, path));
            if (existing != null)
            {
                if (unavailableFolders.Contains(existing.Path))
                    ScanFolder(existing);
                RefreshFilters();
                folder_filter.SelectedItem = existing;
                return;
            }

            string name = Prompt("Nom du dossier", "Nom affiché dans la bibliothèque", GetFolderName(path));
            if (string.IsNullOrWhiteSpace(name))
                return;

            var folderToAdd = new LibraryFolder { Path = path, Name = name };
            if (!ScanFolder(folderToAdd))
            {
                unavailableFolders.Remove(path);
                MessageBox.Show(this, $"Impossible de lire le dossier « {path} ».", "Dossier de sons",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            library.Folders.Add(folderToAdd);
            SaveLibrary();
            RefreshFilters();
        }

        private void OpenBackgroundMenu(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.IsOpen = true;
        }

        private void ChooseBackgroundColor(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true })
            {
                if (custom_background.Background is SolidColorBrush brush)
                    dialog.Color = System.Drawing.Color.FromArgb(brush.Color.R, brush.Color.G, brush.Color.B);
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    SaveBackground($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            }
        }

        private void ChooseBackgroundImage(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choisir une image de fond",
                Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"
            };
            if (dialog.ShowDialog(this) == true)
                SaveBackground(dialog.FileName);
        }

        private void ResetBackground(object sender, RoutedEventArgs e) => SaveBackground(string.Empty);

        private void SaveBackground(string value)
        {
            if (!TryApplyBackground(value))
            {
                MessageBox.Show(this, "Impossible de charger cette image.", "Fond de la soundboard",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var settings = Properties.Settings.Default;
            settings.CustomBackground = value;
            settings.Save();
        }

        private bool TryApplyBackground(string value)
        {
            if (string.IsNullOrEmpty(value))
                custom_background.Background = null;
            else if (value.StartsWith("#", StringComparison.Ordinal))
                custom_background.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            else
            {
                try
                {
                    using (var stream = File.OpenRead(value))
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.StreamSource = stream;
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.DecodePixelWidth = 2560;
                        image.EndInit();
                        custom_background.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                    || ex is FormatException || ex is NotSupportedException)
                {
                    return false;
                }
            }

            return true;
        }

        private void RenameFolder(object sender, RoutedEventArgs e)
        {
            var folder = (LibraryFolder)folder_filter.SelectedItem;
            string name = Prompt("Renommer le dossier", "Nom affiché dans la bibliothèque", folder.Name);
            if (string.IsNullOrWhiteSpace(name))
                return;
            folder.Name = name;
            SaveLibrary();
            RefreshFilters();
        }

        private void EditTags(LibrarySound sound)
        {
            var assigned = GetTags(sound).ToList();
            var colors = new Dictionary<string, string>(library.TagColors, Names);
            var known = library.Tags.Values.SelectMany(tags => tags).Concat(colors.Keys)
                .Distinct(Names).OrderBy(tag => tag, Names).ToList();

            var content = new StackPanel { Margin = new Thickness(16) };
            var editor = new Window
            {
                Owner = this, Title = $"Tags · {sound.Clip.GetName()}", FontFamily = FontFamily,
                Content = content, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };
            var input = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, FontFamily = FontFamily, ItemsSource = known };
            content.Children.Add(new Label { Content = "_Choisir ou écrire un tag", Target = input });
            content.Children.Add(input);
            var add = new Button { Content = "Ajouter le tag", FontFamily = FontFamily, Margin = new Thickness(0, 8, 0, 8) };
            content.Children.Add(add);
            var tagsList = new ListBox { FontFamily = FontFamily, Height = 120 };
            content.Children.Add(tagsList);

            void RefreshAssigned(string selected)
            {
                tagsList.Items.Clear();
                foreach (string tag in assigned)
                {
                    var item = new ListBoxItem { Tag = tag, Content = CreateTagBadge(tag, colors) };
                    tagsList.Items.Add(item);
                    if (Names.Equals(tag, selected))
                        tagsList.SelectedItem = item;
                }
            }

            void AddTypedTag()
            {
                string name = input.Text.Trim();
                if (name.Length == 0)
                    return;
                string tag = known.FirstOrDefault(existing => Names.Equals(existing, name)) ?? name;
                if (!known.Contains(tag, Names))
                {
                    known.Add(tag);
                    known.Sort(Names);
                    input.Items.Refresh();
                }
                if (!assigned.Contains(tag, Names))
                    assigned.Add(tag);

                RefreshAssigned(tag);
                input.SelectedIndex = -1;
                input.Text = string.Empty;
            }

            add.Click += (_, __) => AddTypedTag();
            input.PreviewKeyDown += (_, args) =>
            {
                if (args.Key != System.Windows.Input.Key.Enter || input.IsDropDownOpen)
                    return;
                AddTypedTag();
                args.Handled = true;
            };

            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 12) };
            var color = new Button { Content = "Couleur…", FontFamily = FontFamily, Margin = new Thickness(0, 0, 8, 0) };
            var remove = new Button { Content = "Retirer du son", FontFamily = FontFamily };
            actions.Children.Add(color);
            actions.Children.Add(remove);
            content.Children.Add(actions);
            color.IsEnabled = remove.IsEnabled = false;
            tagsList.SelectionChanged += (_, __) => color.IsEnabled = remove.IsEnabled = tagsList.SelectedItem != null;
            color.Click += (_, __) =>
            {
                string tag = (string)((ListBoxItem)tagsList.SelectedItem).Tag;
                Color current = GetTagColor(tag, colors);
                using (var dialog = new System.Windows.Forms.ColorDialog
                {
                    FullOpen = true, Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
                })
                {
                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                        return;
                    colors[tag] = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
                }
                RefreshAssigned(tag);
            };
            remove.Click += (_, __) =>
            {
                assigned.Remove((string)((ListBoxItem)tagsList.SelectedItem).Tag);
                RefreshAssigned(null);
            };

            var commands = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var save = new Button { Content = "Enregistrer", FontFamily = FontFamily, Margin = new Thickness(0, 0, 8, 0) };
            save.Click += (_, __) =>
            {
                AddTypedTag();
                editor.DialogResult = true;
            };
            commands.Children.Add(save);
            commands.Children.Add(new Button { Content = "Annuler", IsCancel = true, FontFamily = FontFamily });
            content.Children.Add(commands);
            RefreshAssigned(null);
            editor.Loaded += (_, __) => input.Focus();
            if (editor.ShowDialog() != true)
                return;

            if (assigned.Count == 0)
                library.Tags.Remove(sound.Clip.GetPath());
            else
                library.Tags[sound.Clip.GetPath()] = assigned.OrderBy(tag => tag, Names).ToArray();

            library.TagColors = colors;
            SaveLibrary();
            RefreshFilters();
        }

        private static Color GetTagColor(string tag, Dictionary<string, string> colors) =>
            colors.TryGetValue(tag, out string value) ? (Color)ColorConverter.ConvertFromString(value) : Color.FromRgb(86, 71, 121);

        private Border CreateTagBadge(string tag, Dictionary<string, string> colors)
        {
            Color color = GetTagColor(tag, colors);
            double luminance = 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;
            return new Border
            {
                Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(4),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(4, 1, 4, 1),
                Child = new TextBlock
                {
                    Text = tag, FontFamily = FontFamily, FontSize = 11,
                    Foreground = luminance > 0.179 ? Brushes.Black : Brushes.White
                }
            };
        }

        private string Prompt(string title, string instructions, string value)
        {
            var content = new StackPanel { Margin = new Thickness(16) };
            var input = new TextBox { Text = value, Margin = new Thickness(0, 8, 0, 12) };
            content.Children.Add(new Label { Content = instructions, Target = input, Padding = new Thickness(0) });
            content.Children.Add(input);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var dialog = new Window
            {
                Owner = this, Title = title, Content = content, FontFamily = FontFamily, Width = 400, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            var save = new Button { Content = "Enregistrer", FontFamily = FontFamily, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            save.Click += (_, __) => dialog.DialogResult = true;
            buttons.Children.Add(save);
            buttons.Children.Add(new Button { Content = "Annuler", IsCancel = true, FontFamily = FontFamily });
            content.Children.Add(buttons);
            dialog.Loaded += (_, __) => { input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true ? input.Text.Trim() : null;
        }
    }
}
