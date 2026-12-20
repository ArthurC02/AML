using System.Security.Cryptography;
using System.Text;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PartiesAndLists;

public static class ProfileFiles
{
    private const char ByteOrderMark = '﻿';

    /// <summary>The .txt file name of the Profile <paramref name="id"/>, as <see cref="IdOf"/> reads it.</summary>
    public static string FileName(ProfileId id) => $"名單資料_{id}.txt";

    /// <summary>The Profile id of a Profile file's name (<see cref="ProfileFileNames"/>: full-width digits read as half-width).</summary>
    public static ProfileId? IdOf(string fileName) => ProfileFileNames.Parse(fileName) is { IsNews: false } file ? file.ProfileId : null;

    /// <summary>CRLF and LF copies, or the .txt and .html of the same Profile, hash as one version.</summary>
    public static string Hash(string content, IProfileExports exports)
    {
        var text = exports.ExportText(content.TrimStart(ByteOrderMark)).TrimStart(ByteOrderMark);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(WithLfAndNoTrailingBlanks(text))));
    }

    private static string WithLfAndNoTrailingBlanks(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd())).TrimEnd('\n');
}
