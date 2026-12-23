using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Parley.Crm.Domain.SavedViews;

namespace Parley.Crm.Persistence;

/// <summary>
/// Maps a saved table view state to a <c>jsonb</c> column. Null or corrupt stored data fails closed instead of
/// reading back as an open state.
/// </summary>
public static class SavedTableViewStateJsonConverter
{
    public static ValueConverter<SavedTableViewState, JsonDocument> Instance { get; } = new(
        state => JsonSerializer.SerializeToDocument(state),
        document => ReadState(document));

    private static SavedTableViewState ReadState(JsonDocument document)
    {
        if (document is null || document.RootElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            throw new InvalidDataException("A stored saved view state is null.");
        }

        return document.RootElement.Deserialize<SavedTableViewState>()
            ?? throw new InvalidDataException("A stored saved view state is null.");
    }
}
