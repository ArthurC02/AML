using System.Security.Cryptography;
using System.Text;

namespace Aml.Core.SharedKernel.Ids;

public static class TextDigest
{
    public static string Of(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string InUpperCase(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
