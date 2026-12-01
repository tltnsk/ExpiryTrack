using ExpiryTrack.Api.Models;

namespace ExpiryTrack.Api.Services;

public class ItemResult
{
    // the created item
    public Item? Item { get; set; }
    // a business rule failed
    public string? Error { get; set; }
    // errors in rows
    public List<string> RowErrors { get; set; } = new();
    // how many items were imported
    public int CreatedCount { get; set; }
    // item doesn't exist or the user can't see it
    public bool NotFound { get; set; }
}