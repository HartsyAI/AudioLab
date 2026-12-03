using AudioLab.Core.Model;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Components;

/// <summary>A right-click on the ruler: where it landed, and the marker it landed on, if any.</summary>
/// <param name="Press">The press, with its place on the page.</param>
/// <param name="Marker">The marker under the press, or null for a place in time.</param>
public readonly record struct RulerPress(MouseEventArgs Press, MarkerId? Marker);
