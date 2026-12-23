using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Shell.Settings;

/// <summary>Settings, Appearance, Pet (spec/pets.md): one tile per pet, each on the background of the style that shows. The installed collection's
/// tiles follow its file, and are hidden while there are none.</summary>
internal sealed class PetPicker : StackPanel
{
    readonly PetChoice _pets;
    readonly SurfaceStyles _styles;
    readonly TileGroup _tiles = new() { Margin = new Thickness(0, 8, 0, 0) };
    bool _updating;

    public PetPicker(PetChoice pets, SurfaceStyles styles)
    {
        (_pets, _styles) = (pets, styles);
        Margin = new Thickness(0, 0, 0, 16);
        var label = L.T("settings.appearance.pet.label");
        Children.Add(new TextBlock { Text = label, FontSize = 13 });
        Children.Add(new TextBlock { Text = L.T("settings.appearance.pet.description"), Style = (Style)Application.Current.FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        AutomationProperties.SetName(_tiles, label);
        foreach (var id in PetChoice.Ids) _tiles.Children.Add(Tile(id));
        Children.Add(_tiles);
        UiKit.Watch(this, pets, Update, nameof(PetChoice.Selected), nameof(PetChoice.Current), nameof(SurfaceStyles.CollectionPets));
        UiKit.Watch(this, styles, Update, nameof(SurfaceStyles.Selected), nameof(SurfaceStyles.Custom), nameof(SurfaceStyles.Collection));
    }

    /// <summary>Follows the selection, the collection and the style in place, so the focus stays where it is.</summary>
    void Update()
    {
        _updating = true;
        var style = _styles.Current;
        foreach (var tile in _tiles.Tiles)
        {
            var id = (string)tile.DataContext;
            var pet = _pets.Of(id);
            tile.Visibility = pet is null && id != PetChoice.None ? Visibility.Collapsed : Visibility.Visible;
            if (tile.Visibility != Visibility.Visible) continue;
            if (tile.Content is not Preview drawn || !ReferenceEquals(drawn.Pet, pet) || !ReferenceEquals(drawn.Theme, style))
            {
                tile.Content = new Preview(pet, style, tile);
                tile.Tag = pet?.Name ?? L.T("settings.appearance.pet.none");
                // A collection pet can have the built-in one's name: the accessibility name says it is not that one.
                AutomationProperties.SetName(tile, SurfaceStyles.PackIds.Contains(id) ? L.T("settings.appearance.style.custom", pet!.Name) : (string)tile.Tag);
            }
            var selected = id == _pets.Selected;
            tile.IsChecked = selected;
            tile.ToolTip = StyleTiles.Trimmed((string)tile.Tag, selected, tile.Padding) ? tile.Tag : null;
        }
        _tiles.Rove();
        _updating = false;
    }

    RadioButton Tile(string id)
    {
        var tile = new RadioButton { Style = (Style)Application.Current.FindResource("StyleTile"), GroupName = "pet", DataContext = id, Margin = new Thickness(0, 4, 8, 4), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(tile, "pet-" + id);
        tile.Checked += (_, _) => { if (!_updating) _pets.Select(id); };
        return tile;
    }

    /// <summary>A pet at rest on the lower edge of the style's background, 72 x 44. Without one, what it would replace: the picture, the name and the date.</summary>
    sealed class Preview : Grid
    {
        const double PetWidth = 56, PetHeight = 34, Edge = 1;

        public Pet? Pet { get; }
        public ThemeFile? Theme { get; }

        public Preview(Pet? pet, ThemeFile? theme, RadioButton tile)
        {
            (Pet, Theme) = (pet, theme);
            (Width, Height, IsHitTestVisible) = (72, 44, false); // the tile takes the pointer
            Children.Add(StyleTiles.Surface(theme));
            if (pet is null)
            {
                foreach (var (width, height, at) in new[] { (14.0, 14.0, new Thickness(12, 15, 0, 0)), (22, 4, new Thickness(32, 16.5, 0, 0)), (16, 4, new Thickness(32, 23.5, 0, 0)) })
                {
                    var shape = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(height / 2), Margin = at, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                    StyleTiles.Fill(shape, Border.BackgroundProperty, theme is null ? null : StyleTiles.Solid(StyleTiles.TextOf(theme)), "TextPrimaryBrush");
                    Children.Add(shape);
                }
            }
            else
            {
                var scale = Math.Min(PetWidth / pet.Width, PetHeight / pet.Height);
                var picture = new Image
                {
                    Source = pet.Pictures[pet.TilePicture].Small((int)Math.Ceiling(pet.Width * scale * 2)), Width = pet.Width * scale, Height = pet.Height * scale, Stretch = Stretch.Fill,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 44 - Edge - pet.Feet * scale, 0, 0),
                };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                // What hangs below its feet would stand out of the tile.
                Children.Add(new Grid { Clip = new RectangleGeometry(new Rect(Edge, Edge, 72 - 2 * Edge, 44 - 2 * Edge), 7, 7), Children = { picture } });
            }
            Children.Add(StyleTiles.Badge(theme, tile));
        }
    }
}
