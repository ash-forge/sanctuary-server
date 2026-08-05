using System;

namespace SanctuaryServer.Models;

public class GalleryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CardId { get; set; } = "default_card";
    public string ImageUrl { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Caption { get; set; } = "";
    public bool IsFavorite { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
