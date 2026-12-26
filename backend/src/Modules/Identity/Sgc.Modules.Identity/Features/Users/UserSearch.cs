using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// The search on users' names and addresses that the list and the lookup share (Phase 1 task D6), in SQL. Each word typed must be a part of the name
/// or of the address, in any order, whatever the case and the accents (owner's decision, 2026-12-26): a name is stored first name first,
/// and "Joseph Marie" finds Marie Joseph.
/// </summary>
internal static class UserSearch
{
    /// <summary>The longest search, spaces around it not counted.</summary>
    public const int MaxLength = 100;

    /// <summary>The most words in a search. Each is looked for in every user of the tenant, and any signed-in user may send one.</summary>
    public const int MaxWords = 10;

    /// <summary>The distinct words of <paramref name="search"/>, in the order they were typed.</summary>
    public static IReadOnlyList<string> Words(string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        return [.. search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Checks a search: <paramref name="minLength"/> to <see cref="MaxLength"/> characters once trimmed, on one line, as Postgres refuses a NUL
    /// in a parameter, and at most <see cref="MaxWords"/> words. A null one passes.
    /// </summary>
    public static void Validate(ValidationErrors errors, string field, string? search, int minLength)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var trimmed = search?.Trim();
        errors.Length(field, trimmed, minLength, MaxLength);
        if (trimmed is null || errors.Has(field))
        {
            return;
        }

        if (trimmed.Any(char.IsControl))
        {
            errors.Add(field, ValidationCodes.Format);
        }
        else if (Words(trimmed).Count > MaxWords)
        {
            errors.Add(field, ValidationCodes.Length);
        }
    }

    /// <summary>Those of <paramref name="users"/> whose name or address holds each of <paramref name="words"/>.</summary>
    public static IQueryable<User> Matching(this IQueryable<User> users, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        foreach (var word in words)
        {
            // A user without an address compares with NULL, which isn't a match.
            var pattern = LikePattern.Contains(word);
            users = users.Where(user =>
                EF.Functions.ILike(EF.Functions.Unaccent(user.DisplayName), EF.Functions.Unaccent(pattern), LikePattern.Escape)
                || EF.Functions.ILike(EF.Functions.Unaccent(user.Email!), EF.Functions.Unaccent(pattern), LikePattern.Escape));
        }

        return users;
    }

    /// <summary>
    /// The users with a name of which a word starts with the first of <paramref name="words"/> come first, then, among equals, with the next one:
    /// "ana" gives Ana Paul and Marie Ana before Adriana. A hyphen separates words too, as in Jean-Pierre. By name, then id, after that.
    /// </summary>
    public static IOrderedQueryable<User> BestFirst(this IQueryable<User> users, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        IOrderedQueryable<User>? ordered = null;
        foreach (var word in words)
        {
            ordered = ordered is null ? users.OrderByDescending(HasAWordStartingWith(word)) : ordered.ThenByDescending(HasAWordStartingWith(word));
        }

        return (ordered is null ? users.OrderBy(user => user.DisplayName) : ordered.ThenBy(user => user.DisplayName)).ThenBy(user => user.Id);
    }

    private static Expression<Func<User, bool>> HasAWordStartingWith(string word)
    {
        var pattern = LikePattern.StartsAWord(word);
        return user => EF.Functions.ILike(
            " " + EF.Functions.Unaccent(user.DisplayName).Replace("-", " "), EF.Functions.Unaccent(pattern), LikePattern.Escape);
    }
}
