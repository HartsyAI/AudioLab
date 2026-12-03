namespace AudioLab.Web.Session;

/// <summary>Where a grab of a pass's control comes from: the track fader, or a point drag on the lane (D86).</summary>
public enum GrabSource
{
    /// <summary>The track's fader, by the pointer or the Space key.</summary>
    Fader,

    /// <summary>The lane itself: an empty-lane press or a point drag.</summary>
    Lane,
}
