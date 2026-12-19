using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace AudioLab.Web.Screens;

/// <summary>Changes one track property per confirmation, using the project palette, height presets and icon limits.</summary>
public sealed partial class TrackAppearance
{
    private const string Picker = "track-icon-picker";

    private static readonly string[] _names =
        ["Rose", "Coral", "Orange", "Gold", "Lime", "Green", "Teal", "Cyan", "Blue", "Violet", "Purple", "Pink"];

    private static readonly SegmentItem[] _choices =
    [
        new("color", "Colour", Label: "Colour"),
        new("height", "Height", Label: "Height"),
        new("icon", "Icon", Label: "Icon"),
    ];

    private static readonly SegmentItem[] _heights =
        [.. TrackRules.HeightPresets.Select(item => new SegmentItem(item.Name, $"{item.Name}, {item.Height} pixels", Label: item.Name))];

    private bool _open = true;
    private bool _busy;
    private string _property = "color";
    private int _color;
    private string _height = string.Empty;
    private string _text = string.Empty;
    private string? _image;
    private string? _error;

    /// <summary>The selected track, identified independently of the current selection.</summary>
    [Parameter, EditorRequired]
    public Track Track { get; set; } = null!;

    /// <summary>Commands and current edit permission.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Removes the dialog after native focus restoration.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    [Inject]
    private IElementClick Click { get; set; } = default!;

    private string ConfirmText => _property switch
    {
        "height" => "Set height",
        "icon" => Icon is null && Track.Icon is not null ? "Remove icon" : "Set icon",
        _ => "Set colour",
    };

    private string? Icon => _image ?? (string.IsNullOrWhiteSpace(_text) ? null : _text.Trim());

    private string? Block => !Actions.CanEdit ? Actions.Reason ?? "Editing is unavailable." : _property switch
    {
        "height" when _height.Length == 0 => "Choose a lane height.",
        "icon" when Icon is null && Track.Icon is null => "Enter text or choose a small image.",
        "icon" when Icon is { } icon && !TrackIcon.IsValid(icon) => "Choose a shorter icon.",
        _ => null,
    };

    /// <inheritdoc />
    protected override void OnInitialized() => Choose("color");

    private static string ColorName(int index) => _names[index];

    private void Choose(string property)
    {
        if (_busy)
        {
            return;
        }
        _property = property;
        _error = null;
        _color = Colors.Nearest(Track.Color) - 1;
        _height = TrackRules.HeightPresets.FirstOrDefault(item => item.Height == Track.View.Height).Name ?? string.Empty;
        _image = Track.Icon is { } icon && icon.StartsWith("data:", StringComparison.Ordinal) && TrackIcon.IsValid(icon) ? icon : null;
        _text = _image is null ? Track.Icon ?? string.Empty : string.Empty;
    }

    private void ChangeOpen(bool open) => _open = open;

    private void Clear()
    {
        _image = null;
        _text = string.Empty;
        _error = null;
    }

    private async Task LoadAsync(InputFileChangeEventArgs args)
    {
        if (_busy)
        {
            return;
        }
        IBrowserFile file = args.File;
        if (file.ContentType is not ("image/png" or "image/jpeg" or "image/webp") || file.Size is <= 0 or > TrackIcon.MaxImageLength)
        {
            _error = "Choose a small PNG, JPEG or WebP image.";
            return;
        }
        _busy = true;
        try
        {
            await using Stream source = file.OpenReadStream(TrackIcon.MaxImageLength);
            using MemoryStream data = new();
            await source.CopyToAsync(data);
            string image = $"data:{file.ContentType};base64,{Convert.ToBase64String(data.ToArray())}";
            if (!TrackIcon.IsValid(image))
            {
                _error = "The image is too large. Choose a smaller file.";
                return;
            }
            _image = image;
            _error = null;
        }
        catch (IOException)
        {
            _error = "The image could not be read. Choose it again.";
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (_busy || Block is not null)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await (_property switch
            {
                "height" => Actions.Appearance.Height(Track.Id, TrackRules.HeightPresets.Single(item => item.Name == _height).Height),
                "icon" => Actions.Appearance.Icon(Track.Id, Icon),
                _ => Actions.Appearance.Color(Track.Id, Colors.Values[_color]),
            });
            if (result.Succeeded)
            {
                _open = false;
            }
            _error = result.Refusal;
        }
        finally
        {
            _busy = false;
        }
    }
}
