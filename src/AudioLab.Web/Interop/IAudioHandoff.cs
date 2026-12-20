namespace AudioLab.Web.Interop;

/// <summary>One browser file offered by the window that opened this page.</summary>
public interface IAudioHandoff
{
    /// <summary>Listen after the file input is ready.</summary>
    public void Listen();

    /// <summary>The verified origin while a file awaits confirmation.</summary>
    public string Source();

    /// <summary>Consume a pending offer once, before it expires.</summary>
    public bool Take();

    /// <summary>Release the browser file and report the outcome.</summary>
    public void Finish(string status);
}
