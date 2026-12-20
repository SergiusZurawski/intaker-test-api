namespace TaskTrackingSystem.Application.Features.Comments;

/// <summary>The base64 row version the client echoes back on edit/delete (SQL Server rowversion = 8 bytes).</summary>
internal static class RowVersionToken
{
    public static bool TryParse(string? value, out byte[] rowVersion)
    {
        rowVersion = [];
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var buffer = new byte[8];
        if (!Convert.TryFromBase64String(value, buffer, out var written) || written != 8)
            return false;

        rowVersion = buffer;
        return true;
    }
}
