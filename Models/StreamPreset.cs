namespace StreamerHub.Models;

public class StreamPreset
{
    public int Id { get; set; }
    public string PresetName { get; set; } = string.Empty;
    public string StreamTitle { get; set; } = string.Empty;
    public string GameCategory { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ThumbnailPath { get; set; } = string.Empty;
}
