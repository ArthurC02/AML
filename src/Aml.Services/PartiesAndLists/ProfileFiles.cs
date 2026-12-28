using System.Security.Cryptography;
using System.Text;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PartiesAndLists;

public static class ProfileFiles
{
    private const char ByteOrderMark = '﻿';

    public static string FileName(ProfileId id) => new ProfileFileNames.Parsed(id, null).TxtName;

    public static ProfileId? IdOf(string fileName) => ProfileFileNames.Parse(fileName) is { IsNews: false } file ? file.ProfileId : null;

    public static string Hash(string content, IProfileExports exports)
    {
        var text = exports.ExportText(content.TrimStart(ByteOrderMark)).TrimStart(ByteOrderMark);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(WithLfAndNoTrailingBlanks(text))));
    }

    private static string WithLfAndNoTrailingBlanks(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd())).TrimEnd('\n');
}
