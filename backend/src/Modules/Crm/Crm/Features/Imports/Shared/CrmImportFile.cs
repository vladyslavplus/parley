namespace Parley.Crm.Features.Imports.Shared;

/// <summary>A verified imported error report file on local storage, ready to stream to the requester.</summary>
public sealed record CrmImportFile(string Path, string DownloadName);
