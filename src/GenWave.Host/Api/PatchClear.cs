using Microsoft.AspNetCore.Mvc;

namespace GenWave.Host.Api;

/// <summary>
/// The house answer to "a sparse PATCH cannot clear a field" (gh-#670). Sparse PATCH bodies keep reading a
/// <see langword="null"/> or absent field as "leave unchanged"; a body that wants a nullable field emptied
/// names it in a <c>clear</c> array of wire (camelCase) field names: <c>{"clear":["bedMediaId"]}</c>.
/// Each endpoint lists the fields it lets callers clear. An unknown name, a name that endpoint does not let
/// callers clear, or a name that is both set and cleared in the same body is a 400 naming the field, never
/// silently ignored.
/// </summary>
public static class PatchClear
{
    /// <summary>
    /// Maps <paramref name="clear"/> onto <paramref name="clearable"/>'s flags. <paramref name="isSet"/> says
    /// whether the same body also writes a field, so set-and-clear is refused. Returns the OR of the named
    /// flags (<c>default</c> for a null or empty list), or the 400 to send.
    /// </summary>
    public static (TFlags Flags, ProblemDetails? Problem) Resolve<TFlags>(
        IReadOnlyList<string>? clear,
        IReadOnlyDictionary<string, TFlags> clearable,
        Func<string, bool> isSet)
        where TFlags : struct, Enum
    {
        ulong flags = 0;
        foreach (var name in clear ?? [])
        {
            if (!clearable.TryGetValue(name, out var flag))
                return (default, Problem(name, $"cannot be cleared. Fields that can: {string.Join(", ", clearable.Keys)}."));
            if (isSet(name))
                return (default, Problem(name, "cannot be set and cleared in the same edit."));
            flags |= Convert.ToUInt64(flag);
        }
        return ((TFlags)Enum.ToObject(typeof(TFlags), flags), null);
    }

    /// <summary>The 400 for a <c>clear</c> list on a verb that is not a sparse PATCH (a create has nothing
    /// to clear).</summary>
    public static ProblemDetails NotOnCreateProblem() => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title  = "Validation error.",
        Detail = "clear is only accepted on an edit.",
        Extensions = { ["field"] = "clear" },
    };

    static ProblemDetails Problem(string field, string detail) => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title  = "Validation error.",
        Detail = $"{field} {detail}",
        Extensions = { ["field"] = field },
    };
}
