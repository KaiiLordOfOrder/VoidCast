using System;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StreamerHub.Models;

public partial class ContentItem : ObservableObject
{
    public string VideoId { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string BadgeColor { get; set; } = "#9146FF";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;

    [ObservableProperty]
    private Bitmap? _thumbnailBitmap;

    public string ViewCountText { get; set; } = string.Empty;
    public string LikeCountText { get; set; } = "N/A";
    public string CommentCountText { get; set; } = "N/A";
    public string DurationOrType { get; set; } = string.Empty;
    public DateTime PublishedAt { get; set; }
    public string PublishedDateText { get; set; } = string.Empty;
    public string PublishedText => string.IsNullOrEmpty(PublishedDateText) ? PublishedAt.ToString("dd MMM yyyy") : PublishedDateText;
    public string Url { get; set; } = string.Empty;
}
