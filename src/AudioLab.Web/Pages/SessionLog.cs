namespace AudioLab.Web.Pages;

/// <summary>The log messages of the project page, written to the browser's console.</summary>
internal static partial class SessionLog
{
    [LoggerMessage(EventId = 320, Level = LogLevel.Warning, Message = "A step of closing the project page failed; the others still ran.")]
    public static partial void CloseFailed(ILogger logger, Exception exception);
}
