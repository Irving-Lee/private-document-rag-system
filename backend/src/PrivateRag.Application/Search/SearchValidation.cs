namespace PrivateRag.Application.Search;

using PrivateRag.Application.Configuration;
using PrivateRag.Domain.Enums;

/// <summary>Invalid search input; the API layer maps it to 400 Bad Request.</summary>
public sealed class SearchValidationException : Exception
{
    public SearchValidationException(string message)
        : base(message)
    {
    }
}

/// <summary>Turns a client <see cref="SearchRequest"/> into a <see cref="ValidatedSearch"/> or throws with every problem found.</summary>
public static class SearchValidator
{
    public static ValidatedSearch Validate(SearchRequest? request, SearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (request is null)
        {
            throw new SearchValidationException("A search request is required.");
        }

        var errors = new List<string>();

        var query = request.Query?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            errors.Add("The search query is required.");
        }
        else if (query.Length > options.MaxQueryLength)
        {
            errors.Add($"The search query must be at most {options.MaxQueryLength} characters.");
        }

        var top = request.Top ?? options.DefaultTop;
        if (top < 1 || top > options.MaxTop)
        {
            errors.Add($"top must be between 1 and {options.MaxTop}.");
        }

        var docTypes = ValidateDocTypes(request.DocTypes, errors);
        var tags = ValidateTags(request.Tags, errors);

        if (request.DocumentDateFrom is { } from && request.DocumentDateTo is { } to && from > to)
        {
            errors.Add("documentDateFrom must not be after documentDateTo.");
        }

        if (errors.Count > 0)
        {
            throw new SearchValidationException(string.Join(" ", errors));
        }

        return new ValidatedSearch(
            query,
            top,
            new SearchFilters(docTypes, tags, request.DocumentDateFrom, request.DocumentDateTo));
    }

    private static List<string> ValidateDocTypes(IReadOnlyList<string>? values, List<string> errors)
    {
        var result = new List<string>();
        if (values is null)
        {
            return result;
        }

        foreach (var raw in values)
        {
            var value = raw?.Trim() ?? string.Empty;
            if (value.Length == 0)
            {
                continue;
            }

            if (!Enum.TryParse<DocumentType>(value, ignoreCase: true, out var docType) || !Enum.IsDefined(docType))
            {
                errors.Add($"Unknown document type '{value}'. Allowed types: {string.Join(", ", Enum.GetNames<DocumentType>())}.");
                continue;
            }

            if (!result.Contains(docType.ToString(), StringComparer.Ordinal))
            {
                result.Add(docType.ToString());
            }
        }

        return result;
    }

    private static List<string> ValidateTags(IReadOnlyList<string>? values, List<string> errors)
    {
        var result = new List<string>();
        if (values is null)
        {
            return result;
        }

        foreach (var raw in values)
        {
            var tag = raw?.Trim() ?? string.Empty;
            if (tag.Length == 0 || result.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (tag.Length > DocumentStorageOptions.MaxTagLength)
            {
                errors.Add($"Tags must be {DocumentStorageOptions.MaxTagLength} characters or fewer.");
                continue;
            }

            result.Add(tag);
        }

        if (result.Count > DocumentStorageOptions.MaxTagCount)
        {
            errors.Add($"At most {DocumentStorageOptions.MaxTagCount} tags can be used to filter.");
        }

        return result;
    }
}
