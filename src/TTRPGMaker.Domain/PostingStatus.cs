namespace TTRPGMaker.Domain;

/// <summary>
/// The moderation state of a community posting. Only <see cref="Active"/>
/// is used today - everything posted is immediately live and visible to
/// everyone. The other values exist so a future moderation system
/// (review queue, takedowns) has somewhere to go without a schema change.
/// </summary>
public enum PostingStatus
{
    Active,
    PendingReview,
    Rejected,
    TakenDown
}
