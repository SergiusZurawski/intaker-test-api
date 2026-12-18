using System.Globalization;
using System.Text;

namespace TaskTrackingSystem.Application.Features.Comments;

/// <summary>
/// Opaque keyset cursor: the (CreatedAtUtc, Id) of the oldest comment on the current page.
/// Opaque so clients don't depend on its format.
/// </summary>
public readonly record struct CommentCursor(DateTime CreatedAtUtc, Guid Id)
{
    public string Encode()
    {
        var raw = $"{CreatedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture)}_{Id:N}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryDecode(string? value, out CommentCursor cursor)
    {
        cursor = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        try
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(base64)).Split('_');

            if (parts.Length != 2
                || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks
                || !Guid.TryParseExact(parts[1], "N", out var id))
                return false;

            cursor = new CommentCursor(new DateTime(ticks, DateTimeKind.Utc), id);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
