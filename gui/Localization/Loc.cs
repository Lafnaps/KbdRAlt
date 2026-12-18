// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.Globalization;
using System.IO;
using System.Text.Json;

namespace KbdRAlt.Config;

// UI strings only. Keep the driver ABI, scan codes and portable JSON culture independent.
internal static class Loc
{
    internal static readonly IReadOnlyDictionary<string,string> Languages =
        new Dictionary<string,string> { ["en"]="English", ["ar"]="العربية", ["zh-Hans"]="简体中文", ["ru"]="Русский" };
    private static readonly Dictionary<string,string> English = ReadPack("en");
    internal static string Code { get; private set; } = "en";
    internal static IReadOnlyDictionary<string,string> Strings { get; private set; } = English;

    internal static Dictionary<string,string> ReadPack(string code) {
        using var stream=typeof(Loc).Assembly.GetManifestResourceStream($"KbdRAlt.Locale.{code}.json")
            ?? throw new InvalidDataException(code);
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream) ?? throw new InvalidDataException(code);
    }
    internal static void Select(string code) {
        Code=Languages.ContainsKey(code)?code:"en";
        if(Code=="en") { Strings=English; return; }
        var pack=ReadPack(Code);
        foreach(var (id,value) in English) pack.TryAdd(id,value);
        Strings=pack;
    }
    internal static string T(string id)=>Strings[id];
    internal static string F(string id,params object?[] values)=>
        string.Format(CultureInfo.InvariantCulture,T(id),values);
}
