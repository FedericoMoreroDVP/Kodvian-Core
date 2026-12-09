namespace Kodvian.Core.Application.Projects.Requests;

public class ProjectDriveLinkRequestDto
{
    public string? GoogleDriveFolderUrl { get; set; }
    public DateTime? ExpectedUpdatedAt { get; set; }
}
