using System.Net.Sockets;

namespace Jotter.Core;

/// <summary>
/// Why an online service could not be used, and with that whether trying again later makes sense.
/// android/core CloudFailure does the same (cases in testdata/shared/cloud-failure.json).
/// </summary>
public enum CloudFailure
{
    /// <summary>No connection, or something on the way (VPN, proxy) refuses it: passes by itself, and trying costs nothing.</summary>
    Offline,
    /// <summary>The service is overloaded, limits the rate or did not answer in time: passes by itself, but trying may cost quota.</summary>
    Busy,
    /// <summary>Key refused or no credit left: only the user can change that.</summary>
    Account,
    /// <summary>This request is refused (recording too large, unknown model): it would be refused again.</summary>
    Rejected,
}

public static class CloudFailures
{
    public static bool Passes(this CloudFailure f) => f is CloudFailure.Offline or CloudFailure.Busy;

    /// <summary>
    /// Google's answer when the prepaid billing account behind a Gemini key is empty. It does not switch such a key to the free
    /// tier, so the user needs to know what to do. The status was 429 until September 2026 and is 402 since.
    /// </summary>
    /// <param name="error">The answer, or an error message that contains it.</param>
    public static bool NoGeminiCredit(string error) => error.Contains("prepayment credits", StringComparison.OrdinalIgnoreCase);

    /// <param name="body">The answer of the service: some name an empty account "too many requests".</param>
    public static CloudFailure OfStatus(int status, string body)
    {
        bool Says(string s) => body.Contains(s, StringComparison.OrdinalIgnoreCase);
        return status switch
        {
            429 when Says("insufficient_quota") || NoGeminiCredit(body) => CloudFailure.Account,
            // Groq's answer to an address it does not serve (VPN exit): the key is fine.
            403 when Says("check your network settings") => CloudFailure.Offline,
            401 or 402 or 403 => CloudFailure.Account,
            408 or 425 or 429 or >= 500 => CloudFailure.Busy,
            _ => CloudFailure.Rejected,
        };
    }

    public static CloudFailure Of(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException)
            switch (ex)
            {
                case HttpRequestException { StatusCode: { } status }: return OfStatus((int)status, ex.Message);
                case HttpRequestException or SocketException: return CloudFailure.Offline;
                case OperationCanceledException or TimeoutException or IOException: return CloudFailure.Busy;
            }
        return CloudFailure.Rejected;
    }
}
