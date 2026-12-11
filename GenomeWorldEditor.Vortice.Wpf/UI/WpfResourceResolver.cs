using GenomeWorldEditor.Dx11.Formats.Mesh;
using GenomeWorldEditor.Dx11.Formats.Pak;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Rendering;
using System.IO;
using System.Numerics;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal sealed class WpfResourceResolver
{
    private readonly List<string> _roots = new();
    private readonly Dictionary<string, string> _fileIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _fileIndexFull = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]?> _texCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (PakStore.PakItem pak, G3PakArchive.Entry entry)> _pakIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (PakStore.PakItem pak, G3PakArchive.Entry entry)> _pakIndexFull = new(StringComparer.OrdinalIgnoreCase);
    public PakStore? Paks { get; set; }
    public int IndexedDiskFiles => _fileIndex.Count;
    public int IndexedPakEntries => _pakIndex.Count;
    public IReadOnlyList<string> Roots => _roots;
    public IEnumerable<(string name, string source, string location)> EnumerateEntries()
    {
        foreach (var kv in _fileIndexFull) yield return (kv.Key, "disk", kv.Value);
        foreach (var kv in _pakIndexFull) yield return (kv.Key, "pak", kv.Value.pak.PakPath + " :: " + (kv.Value.entry.Name ?? ""));
    }

    public IEnumerable<(string name, string source)> EnumerateVfs(string? filter = null, int max = 2000)
    {
        int n = 0;
        foreach (var kv in _fileIndexFull)
        {
            if (filter != null && kv.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            yield return (kv.Key, "disk");
            if (++n >= max) yield break;
        }
        foreach (var kv in _pakIndexFull)
        {
            if (_fileIndexFull.ContainsKey(kv.Key)) continue;
            if (filter != null && kv.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            yield return (kv.Key, "pak:" + Path.GetFileName(kv.Value.pak.PakPath));
            if (++n >= max) yield break;
        }
    }

    public void AddRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = Path.GetFullPath(path);
        if (!_roots.Contains(full, StringComparer.OrdinalIgnoreCase)) _roots.Add(full);
    }

    public void IndexRoots()
    {
        _fileIndex.Clear();
        _fileIndexFull.Clear();
        _pakIndex.Clear();
        _pakIndexFull.Clear();
        foreach (var root in _roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                var stack = new Stack<string>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(cur, "*.*", SearchOption.TopDirectoryOnly))
                        {
                            string name = Path.GetFileName(file);
                            if (!_fileIndex.ContainsKey(name)) _fileIndex[name] = file;
                            string rel = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\','/');
                            if (!_fileIndexFull.ContainsKey(rel)) _fileIndexFull[rel] = file;
                        }
                        foreach (var d in Directory.EnumerateDirectories(cur)) stack.Push(d);
                    }
                    catch { /* skip inaccessible dirs */ }
                }
            }
            catch { }
        }
        if (Paks != null)
        {
            foreach (var pak in Paks.Paks)
            {
                foreach (var e in pak.Archive.Entries)
                {
                    string full = (e.Name ?? "").Replace('\\','/').TrimStart('/');
                    string leaf = Path.GetFileName(full) ?? string.Empty;
                    if (leaf.Length == 0) continue;
                    if (!_pakIndex.ContainsKey(leaf)) _pakIndex[leaf] = (pak, e); // disk has priority via ResolveByName
                    if (full.Length > 0 && !_pakIndexFull.ContainsKey(full)) _pakIndexFull[full] = (pak, e);
                }
            }
        }
    }

    public string? ResolveByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string norm = name.Replace('\\', '/').TrimStart('/');
        if (_fileIndexFull.TryGetValue(norm, out var pfull)) return pfull;
        string leaf = Path.GetFileName(norm) ?? string.Empty;
        if (_fileIndex.TryGetValue(leaf, out var p)) return p;
        foreach (var root in _roots)
        {
            string c = Path.Combine(root, leaf);
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public sealed class MaterialTexInfo
    {
        public byte[]? DiffuseDds;
        public byte[]? NormalDds;
        public byte[]? SpecularDds;
        public bool HasAlpha;
    }

    public MaterialTexInfo? TryLoadMaterialTextures(string? materialName)
    {
        if (string.IsNullOrWhiteSpace(materialName)) return null;
        string matLeaf = Path.GetFileName(materialName.Replace('\\', '/'));
        string baseName = Path.GetFileNameWithoutExtension(matLeaf);
        if (baseName.EndsWith("_mat", StringComparison.OrdinalIgnoreCase)) baseName = baseName.Substring(0, baseName.Length - 4);
        string[] matNames = { matLeaf, baseName + ".xshmat", baseName + "._xmat", baseName + ".xmat", Path.ChangeExtension(matLeaf, ".xshmat"), Path.ChangeExtension(matLeaf, "._xmat") };
        foreach (var mn in matNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                XshmatData? mat = null;
                string? matPath = ResolveByName(mn);
                if (matPath != null) mat = XshmatParser.Parse(matPath);
                else { byte[]? matBytes = ReadBytesByName(mn); if (matBytes != null) mat = XshmatParser.Parse(matBytes); }
                if (mat == null) continue;
                var info = new MaterialTexInfo { HasAlpha = mat.HasAlphaHint };
                string? diff = mat.DiffuseTexture.Length > 0 ? mat.DiffuseTexture : mat.TextureHints.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(diff))
                    info.DiffuseDds = TryLoadTextureByName(diff) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(diff), ".ximg")) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(diff), "._ximg"));
                if (!string.IsNullOrWhiteSpace(mat.NormalTexture))
                    info.NormalDds = TryLoadTextureByName(mat.NormalTexture) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(mat.NormalTexture), ".ximg"));
                if (!string.IsNullOrWhiteSpace(mat.SpecularTexture))
                    info.SpecularDds = TryLoadTextureByName(mat.SpecularTexture) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(mat.SpecularTexture), ".ximg"));
                if (info.DiffuseDds != null || info.NormalDds != null || info.SpecularDds != null) return info;
                foreach (var hint in mat.TextureHints)
                {
                    var tex = TryLoadTextureByName(hint) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(hint), ".ximg")) ?? TryLoadTextureByName(Path.ChangeExtension(Path.GetFileName(hint), "._ximg"));
                    if (tex != null && tex.Length > 0) { info.DiffuseDds = tex; return info; }
                }
            }
            catch { }
        }
        // direct texture-name fallbacks (material name may map to image name)
        string[] texFallbacks = {
            baseName + "._ximg", baseName + ".ximg", baseName + ".dds",
            baseName + "_DIFF._ximg", baseName + "_DIFF.ximg",
            baseName + "_D._ximg", baseName + "_D.ximg",
            baseName + "_C._ximg", baseName + "_C.ximg",
        };
        foreach (var tf in texFallbacks.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var fb = TryLoadTextureByName(tf);
            if (fb != null && fb.Length > 0) return new MaterialTexInfo { DiffuseDds = fb };
        }
        return null;
    }

    public byte[]? TryLoadTextureDdsForMaterial(string? materialName)
    {
        return TryLoadMaterialTextures(materialName)?.DiffuseDds;
    }

    public byte[]? TryLoadTextureByNameDirect(string? name) => TryLoadTextureByName(name);

    public byte[]? TryLoadTextureByBaseName(string? baseName)
    {
        if (string.IsNullOrWhiteSpace(baseName)) return null;
        string b = baseName.ToLowerInvariant();
        // exact common G3 patterns
        string[] exts = { "._ximg", ".ximg", ".dds" };
        string[] suffixes = { "", "_diff", "_dif", "_d", "_c", "_col", "_color", "_diffuse", "_albedo" };
        foreach (var suf in suffixes)
            foreach (var ext in exts)
            {
                var t = TryLoadTextureByName(b + suf + ext);
                if (t != null && t.Length > 0) return t;
            }
        // fuzzy: scan index for files starting with basename
        foreach (var kv in _fileIndex)
        {
            string k = kv.Key.ToLowerInvariant();
            if (!k.StartsWith(b, StringComparison.OrdinalIgnoreCase)) continue;
            if (!(k.EndsWith("._ximg") || k.EndsWith(".ximg") || k.EndsWith(".dds"))) continue;
            var t = TryLoadTextureByName(kv.Key);
            if (t != null && t.Length > 0) return t;
        }
        foreach (var kv in _pakIndex)
        {
            string k = kv.Key.ToLowerInvariant();
            if (!k.StartsWith(b, StringComparison.OrdinalIgnoreCase)) continue;
            if (!(k.EndsWith("._ximg") || k.EndsWith(".ximg") || k.EndsWith(".dds"))) continue;
            var t = TryLoadTextureByName(kv.Key);
            if (t != null && t.Length > 0) return t;
        }
        return null;
    }

    private byte[]? TryLoadTextureByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string key = Path.GetFileName(name.Replace('\\','/'));
        if (_texCache.TryGetValue(key, out var cached)) return cached;
        byte[]? result = null;

        // build candidate names: original + compiled G3 variants (._ximg/.ximg/.dds)
        var candidates = new List<string>();
        candidates.Add(name);
        string leaf = Path.GetFileName(name.Replace('\\','/'));
        string baseNoExt = Path.GetFileNameWithoutExtension(leaf);
        // G3 compiled textures are usually ._ximg; also try .ximg/.dds
        foreach (var ext in new[] { "._ximg", ".ximg", ".dds" })
        {
            candidates.Add(baseNoExt + ext);
            candidates.Add(Path.ChangeExtension(leaf, ext));
        }
        // also try without any extension weirdness
        candidates.Add(baseNoExt);

        foreach (var cand in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // try disk path
            string? texPath = ResolveByName(cand);
            if (texPath != null)
            {
                result = LoadTextureBytesFromPath(texPath);
                if (result != null && result.Length > 0) break;
            }
            // try pak bytes
            byte[]? data = ReadBytesByName(cand);
            if (data != null)
            {
                string ext = Path.GetExtension(cand).ToLowerInvariant();
                result = DecodeTextureBytes(data, ext);
                if (result != null && result.Length > 0) break;
            }
        }

        _texCache[key] = result;
        return result;
    }

    private static byte[]? LoadTextureBytesFromPath(string texPath)
    {
        try
        {
            string texExt = Path.GetExtension(texPath).ToLowerInvariant();
            if (texExt == ".ximg" || texExt == "._ximg") return XimgParser.Parse(texPath).Payload;
            if (texExt == ".dds") return File.ReadAllBytes(texPath);
            // try as ximg anyway (some G3 files have odd naming)
            if (texExt == ".tga" || texExt == ".png" || texExt == ".jpg") return null;
        }
        catch { }
        return null;
    }

    private static byte[]? DecodeTextureBytes(byte[] data, string ext)
    {
        try
        {
            if (ext == ".ximg" || ext == "._ximg") return XimgParser.Parse(data).Payload;
            if (ext == ".dds") return data;
        }
        catch { }
        return null;
    }

    public LoadedMeshData? LoadMeshByName(string? meshName)
    {
        string? path = ResolveByName(meshName);
        if (path != null) return LoadMeshFromPath(path);
        byte[]? data = ReadBytesByName(meshName);
        if (data == null) return null;
        string ext = Path.GetExtension(meshName ?? "").ToLowerInvariant();
        XmshData mesh = (ext == ".xact" || ext == "._xmac") ? ToXmshData(XactGeometryParser.Parse(data, meshName ?? "")) : XmshParser.Parse(data);
        return BuildMesh(mesh, meshName ?? "");
    }

    public byte[]? ReadBytesByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string? path = ResolveByName(name);
        if (path != null) { try { return File.ReadAllBytes(path); } catch { } }
        string norm = name.Replace('\\','/').TrimStart('/');
        string leaf = Path.GetFileName(norm) ?? string.Empty;
        if (_pakIndexFull.TryGetValue(norm, out var foundFull))
        {
            if (foundFull.pak.VolumePaths.Length > 1) return foundFull.pak.Archive.ReadEntry(foundFull.entry, foundFull.pak.VolumePaths);
            return foundFull.pak.Archive.ReadEntry(foundFull.entry, foundFull.pak.PakPath);
        }
        if (_pakIndex.TryGetValue(leaf, out var found))
        {
            if (found.pak.VolumePaths.Length > 1) return found.pak.Archive.ReadEntry(found.entry, found.pak.VolumePaths);
            return found.pak.Archive.ReadEntry(found.entry, found.pak.PakPath);
        }
        return Paks?.ReadByName(name);
    }

    public LoadedMeshData? LoadMeshFromPath(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        XmshData mesh = (ext == ".xact" || ext == "._xmac") ? ToXmshData(XactGeometryParser.Parse(path)) : XmshParser.Parse(path);
        return BuildMesh(mesh, path);
    }

    private static LoadedMeshData BuildMesh(XmshData mesh, string sourceName)
    {
        var data = new LoadedMeshData { SourceName = sourceName };
        var subs = new List<LoadedMeshData.Sub>(mesh.SubMeshes.Count);
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool hasPos = false;
        for (int si = 0; si < mesh.SubMeshes.Count; si++)
        {
            var sm = mesh.SubMeshes[si];
            int vcount = sm.Positions.Count / 3;
            if (vcount == 0 || sm.Indices.Count == 0) continue;
            var verts = new VertexPositionNormalTexture[vcount];
            for (int i = 0; i < vcount; i++)
            {
                int o = i * 3;
                var p = new Vector3(sm.Positions[o], sm.Positions[o + 1], sm.Positions[o + 2]);
                var uv = i * 3 < sm.Uvws.Count ? new Vector2(sm.Uvws[i * 3], sm.Uvws[i * 3 + 1]) : Vector2.Zero;
                verts[i] = new VertexPositionNormalTexture(p, Vector3.UnitY, uv);
                min = Vector3.Min(min, p); max = Vector3.Max(max, p); hasPos = true;
            }
            ComputeNormals(verts, sm.Indices);
            subs.Add(new LoadedMeshData.Sub { Vertices = verts, Indices = sm.Indices.ToArray(), MaterialName = sm.MaterialName });
        }
        data.SubMeshes = subs.ToArray();
        if (hasPos)
        {
            data.Center = (min + max) * 0.5f;
            Vector3 ext2 = max - min;
            data.Radius = Math.Max(ext2.X, Math.Max(ext2.Y, ext2.Z)) * 0.5f;
            if (data.Radius < 0.0001f) data.Radius = 1f;
        }
        return data;
    }

    private static void ComputeNormals(VertexPositionNormalTexture[] verts, List<uint> indices)
    {
        var normals = new Vector3[verts.Length];
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            int ia = (int)indices[i]; int ib = (int)indices[i + 1]; int ic = (int)indices[i + 2];
            if ((uint)ia >= (uint)verts.Length || (uint)ib >= (uint)verts.Length || (uint)ic >= (uint)verts.Length) continue;
            Vector3 a = verts[ia].Position; Vector3 b = verts[ib].Position; Vector3 c = verts[ic].Position;
            Vector3 n = Vector3.Cross(b - a, c - a);
            float len = n.Length();
            if (len > 1e-8f) n /= len; else n = Vector3.UnitY;
            normals[ia] += n; normals[ib] += n; normals[ic] += n;
        }
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 n = normals[i]; float len = n.Length();
            n = len > 1e-8f ? n / len : Vector3.UnitY;
            verts[i] = new VertexPositionNormalTexture(verts[i].Position, n, verts[i].TextureCoordinate);
        }
    }

    private static XmshData ToXmshData(XactMeshData act)
    {
        var mesh = new XmshData();
        for (int i = 0; i < act.SubMeshes.Count; i++)
        {
            var s = act.SubMeshes[i];
            var sm = new XmshData.SubMesh();
            sm.MaterialName = s.MaterialName;
            sm.Positions.AddRange(s.Positions);
            sm.Uvws.AddRange(s.Uvws);
            sm.Indices.AddRange(s.Indices);
            mesh.SubMeshes.Add(sm);
        }
        return mesh;
    }
}
