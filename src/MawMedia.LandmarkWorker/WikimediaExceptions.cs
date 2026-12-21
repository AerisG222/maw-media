namespace MawMedia.LandmarkWorker;

// wikimedia said to slow down.  ends the pass: the budget is the backoff, so
// there is no waiting and retrying within one
public sealed class WikimediaRateLimitedException
    : Exception
{
    public TimeSpan? RetryAfter { get; }

    public WikimediaRateLimitedException()
    {
    }

    public WikimediaRateLimitedException(string message)
        : base(message)
    {
    }

    public WikimediaRateLimitedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public WikimediaRateLimitedException(TimeSpan? retryAfter)
        : base($"rate limited by wikimedia, retry after {retryAfter?.ToString() ?? "unspecified"}")
    {
        RetryAfter = retryAfter;
    }
}

// a response that arrived but could not be used - an api error, or json that is
// not the shape asked for.  unlike a failed request this is about what was
// asked, so the cell it was for is marked failed and the pass moves on
public sealed class WikimediaResponseException
    : Exception
{
    public WikimediaResponseException()
    {
    }

    public WikimediaResponseException(string message)
        : base(message)
    {
    }

    public WikimediaResponseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
