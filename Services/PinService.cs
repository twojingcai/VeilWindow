using System.Security.Cryptography;
using System.Text;

namespace VeilWindow.Services;

public static class PinService
{
    private const string Salt = "VeilWindow.PIN.v1";

    public static string Hash(string pin)
    {
        var bytes = Encoding.UTF8.GetBytes(Salt + pin);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static bool Verify(string? storedHash, string pin)
    {
        if (string.IsNullOrEmpty(storedHash)) return true;
        var candidate = Hash(pin);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(storedHash),
            Encoding.UTF8.GetBytes(candidate));
    }
}
