namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Server-managed ordering for short lists (an ability's attributes, an
/// attribute's enum options). Clients never choose position numbers: new
/// items are appended, deletes close the gap, and reordering is done by
/// sending the complete list of ids in the desired order. Positions are
/// therefore always exactly 1..n with no ties and no gaps.
/// </summary>
public static class OrderingHelper
{
    /// <summary>
    /// Applies a client-supplied ordering. <paramref name="requestedIds"/> must
    /// contain every item's id exactly once - no missing, extra, or duplicate
    /// ids - otherwise nothing is changed and an error message is returned.
    /// Returns null on success.
    /// </summary>
    public static string? TryReorder<T>(
        IReadOnlyList<T> items,
        IReadOnlyList<Guid>? requestedIds,
        Func<T, Guid> getId,
        Action<T, int> setPosition)
    {
        if (requestedIds is null)
        {
            return "'ids' is required: send every id in the order you want them.";
        }

        if (requestedIds.Count != items.Count || requestedIds.Distinct().Count() != requestedIds.Count)
        {
            return $"'ids' must list each of the {items.Count} existing items exactly once.";
        }

        var byId = items.ToDictionary(getId);
        if (requestedIds.Any(id => !byId.ContainsKey(id)))
        {
            return "'ids' contains an id that doesn't belong to this list.";
        }

        for (var i = 0; i < requestedIds.Count; i++)
        {
            setPosition(byId[requestedIds[i]], i + 1);
        }

        return null;
    }

    /// <summary>
    /// Reorders a list some of whose items the user can't see (hidden group
    /// content): <paramref name="requestedIds"/> lists every visible item
    /// once, and the hidden ones keep their places while the visible ones
    /// fill the other places in the requested order. With nothing hidden this
    /// is <see cref="TryReorder"/>.
    /// </summary>
    public static string? TryReorderVisible<T>(
        IReadOnlyList<T> items,
        Func<T, bool> isVisible,
        IReadOnlyList<Guid>? requestedIds,
        Func<T, Guid> getId,
        Func<T, int> getPosition,
        Action<T, int> setPosition)
    {
        var ordered = items.OrderBy(getPosition).ThenBy(getId).ToList();
        var visible = ordered.Where(isVisible).ToList();
        var error = TryReorder(visible, requestedIds, getId, (_, _) => { });
        if (error is not null)
        {
            return error;
        }

        var byId = visible.ToDictionary(getId);
        var queue = new Queue<T>(requestedIds!.Select(id => byId[id]));
        var position = 1;
        foreach (var item in ordered)
        {
            setPosition(isVisible(item) ? queue.Dequeue() : item, position++);
        }

        return null;
    }

    /// <summary>Assigns positions 1..n to items already in their desired order (used after a delete to close the gap).</summary>
    public static void Renumber<T>(IEnumerable<T> orderedItems, Action<T, int> setPosition)
    {
        var position = 1;
        foreach (var item in orderedItems)
        {
            setPosition(item, position++);
        }
    }
}
