namespace IPSwitcher.Infrastructure.Updates;

internal static class LimitedContent
{
    /// <summary>Reads an answer completely, but never more than expected.</summary>
    /// <exception cref="HttpRequestException">The answer is too large.</exception>
    public static async Task<byte[]> ReadAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (result.Length + read > limit)
            {
                throw new HttpRequestException("The answer is too large.");
            }

            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }
}
