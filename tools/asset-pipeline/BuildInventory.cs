using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>A04-10。仅复制到隔离的 Assets/Editor 使用，导出实际启用场景的依赖，不保存场景。</summary>
public static class BuildInventory
{
    private static readonly Regex GuidField = new Regex(@"\bguid:\s*([0-9a-fA-F]{32})\b");

    private static string Line(params string[] fields)
        => string.Join(",", fields.Select(s => "\"" + s.Replace("\"", "\"\"") + "\""));

    public static void Export()
    {
        var dir = Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!File.Exists(Path.Combine(dir, ".voyage-lab"))) throw new InvalidOperationException("Isolated build required");
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0 || scenes.Any(s => !File.Exists(s))) throw new InvalidDataException("Invalid scene list");
        var sources = scenes.ToDictionary(s => s, s => new HashSet<string>(AssetDatabase.GetDependencies(s, true)));
        var active = new HashSet<string>(sources.Values.SelectMany(s => s).Where(s => s.StartsWith("Assets/")));
        foreach (var path in AssetDatabase.GetAllAssetPaths().Where(s => s.StartsWith("Assets/") &&
                     (s.EndsWith(".mat") || s.Contains("/Resources/")) && File.Exists(s)))
            active.Add(path);
        int missing = 0;
        var utf = new UTF8Encoding(false);
        using var list = new StreamWriter(Path.Combine(dir, "references.csv"), false, utf);
        using var lost = new StreamWriter(Path.Combine(dir, "missing.csv"), false, utf);
        list.WriteLine("asset,guid,scene_roots,resources,source_bytes,sha256");
        lost.WriteLine("asset,guid");
        using var sha = SHA256.Create();
        foreach (var path in active.OrderBy(s => s, StringComparer.Ordinal))
        {
            if (!File.Exists(path)) throw new FileNotFoundException(path);
            var data = File.ReadAllBytes(path);
            string owners = string.Join("|", scenes.Where(s => sources[s].Contains(path))
                .Select(s => Path.GetFileNameWithoutExtension(s)));
            list.WriteLine(Line(path, AssetDatabase.AssetPathToGUID(path), owners,
                path.Contains("/Resources/") ? "1" : "0", data.LongLength.ToString(),
                BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant()));
            // 跳过二进制、脚本与非 Unity YAML。内建资源没有工程文件路径。
            if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%YAML") continue;
            foreach (string guid in GuidField.Matches(Encoding.UTF8.GetString(data))
                        .Cast<Match>().Select(m => m.Groups[1].Value).Distinct())
            {
                if (guid.StartsWith("0000000000000000") || !string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(guid))) continue;
                missing++;
                lost.WriteLine(Line(path, guid));
            }
        }
        Debug.Log($"[Inventory] scenes={scenes.Length} projectAssets={active.Count} missing={missing}");
    }
}
