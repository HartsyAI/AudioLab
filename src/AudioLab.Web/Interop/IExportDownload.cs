using AudioLab.Core.Api;
using AudioLab.Core.Model;

namespace AudioLab.Web.Interop;

/// <summary>Downloads a complete server render of the open project, as a mix or a ZIP of stems.</summary>
public interface IExportDownload
{
    /// <summary>Starts the browser download only once the response is complete.</summary>
    public Task SaveAsync(ProjectId project, bool stems, ExportRequest request, CancellationToken cancellationToken);
}
