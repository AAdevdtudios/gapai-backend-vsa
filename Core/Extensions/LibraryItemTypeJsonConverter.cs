using System.Text.Json;
using System.Text.Json.Serialization;
using Core.Domain.Entities;

namespace Core.Extensions
{
  public sealed class LibraryItemTypeJsonConverter : JsonConverter<LibraryItemType>
  {
    public override LibraryItemType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
      if (reader.TokenType == JsonTokenType.Number)
      {
        var numericValue = reader.GetInt32();
        if (Enum.IsDefined(typeof(LibraryItemType), numericValue))
        {
          return (LibraryItemType)numericValue;
        }

        throw new JsonException($"Unknown LibraryItemType numeric value: {numericValue}");
      }

      if (reader.TokenType != JsonTokenType.String)
      {
        throw new JsonException($"Unexpected token {reader.TokenType} when parsing LibraryItemType.");
      }

      var stringValue = reader.GetString()?.Trim().ToLowerInvariant();
      return stringValue switch
      {
        "docs" => LibraryItemType.Docs,
        "url" => LibraryItemType.Url,
        "note" => LibraryItemType.Note,
        _ => throw new JsonException($"Unknown LibraryItemType value: {stringValue}")
      };
    }

    public override void Write(Utf8JsonWriter writer, LibraryItemType value, JsonSerializerOptions options)
    {
      var stringValue = value switch
      {
        LibraryItemType.Docs => "docs",
        LibraryItemType.Url => "url",
        LibraryItemType.Note => "note",
        _ => throw new JsonException($"Unknown LibraryItemType value: {value}")
      };
      writer.WriteStringValue(stringValue);
    }
  }
}
