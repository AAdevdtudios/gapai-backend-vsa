using Core.Domain.Entities;
using System;

namespace Core.Features.LibraryItems.List;

public static class LibraryItemTypeParser
{
  public static LibraryItemType? ParseType(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    if (int.TryParse(value, out var numeric) && Enum.IsDefined(typeof(LibraryItemType), numeric))
    {
      return (LibraryItemType)numeric;
    }

    if (Enum.TryParse<LibraryItemType>(value, true, out var parsed))
    {
      return parsed;
    }

    return null;
  }
}