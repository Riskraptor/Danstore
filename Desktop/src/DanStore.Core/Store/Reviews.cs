namespace DanStore.Core.Store;

/// <summary>An app's star ratings: the average, and how many people gave each number of stars.</summary>
public sealed record RatingSummary(double? Average, long OneStar, long TwoStars, long ThreeStars, long FourStars, long FiveStars)
{
    public long Total => OneStar + TwoStars + ThreeStars + FourStars + FiveStars;

    /// <summary>How many people gave <paramref name="stars"/> stars (1 to 5).</summary>
    public long CountFor(int stars) => stars switch
    {
        1 => OneStar,
        2 => TwoStars,
        3 => ThreeStars,
        4 => FourStars,
        5 => FiveStars,
        _ => 0,
    };

    /// <summary>The part (0 to 1) of all ratings that gave <paramref name="stars"/> stars.</summary>
    public double ShareOf(int stars) => Total > 0 ? (double)CountFor(stars) / Total : 0;
}

/// <summary>One person's review of an app.</summary>
public sealed record Review(
    string Id,
    string? Author,
    int Rating,
    string? Title,
    string? Text,
    DateTime? SubmittedUtc,
    int HelpfulYes,
    int HelpfulNo);

/// <summary>The orders the Store can list reviews in.</summary>
public enum ReviewOrder
{
    MostHelpful,
    Newest,
}

/// <summary>
/// A page of reviews. <paramref name="NextSkip"/> is where the next page
/// starts; <paramref name="Total"/> is how many reviews there are in all, as
/// the Store says.
/// </summary>
public sealed record ReviewPage(IReadOnlyList<Review> Reviews, int NextSkip, int Total)
{
    public bool HasMore => NextSkip < Total;
}
