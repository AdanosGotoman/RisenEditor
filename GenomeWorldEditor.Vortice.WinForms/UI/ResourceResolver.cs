using GenomeWorldEditor.Dx11.Formats.Mesh;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Rendering;
using System.Numerics;

namespace GenomeWorldEditor.Dx11.WinForms.UI;

internal sealed class ResourceResolver
{
    private readonly List<string> _roots = new();
    private readonly Dictionary<string, string> _fileIndex = new(StringComparer.OrdinalIgnoreCase);

    public void AddRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = Path.GetFullPath(path);
        if (!_roots.Contains(full, StringComparer.OrdinalIgnoreCase)) _roots.Add(full);
    }

    public void IndexRoots()
    {
        _fileIndex.Clear();
        foreach (var root in _roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (!_fileIndex.ContainsKey(name)) _fileIndex[name] = file;
            }
        }
    }

    public string? ResolveByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string leaf = Path.GetFileName(name.Replace('\\', '/'));
        if (_fileIndex.TryGetValue(leaf, out var p)) return p;
        // try direct in roots
        foreach (var root in _roots)
        {
            string c = Path.Combine(root, leaf);
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public byte[]? TryLoadTextureDdsForMaterial(string? materialName)
    {
        if (string.IsNullOrWhiteSpace(materialName)) return null;
        string matLeaf = Path.GetFileName(materialName.Replace('\\', '/'));
        // try ._xmat / .xshmat
        string[] matNames = { matLeaf, Path.ChangeExtension(matLeaf, "._xmat"), Path.ChangeExtension(matLeaf, ".xshmat"), matLeaf + "._xmat" };
        foreach (var mn in matNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? matPath = ResolveByName(mn);
            if (matPath == null) continue;
            try
            {
                var mat = XshmatParser.Parse(matPath);
                foreach (var hint in mat.TextureHints)
                {
                    string? texPath = ResolveByName(hint);
                    if (texPath == null) texPath = ResolveByName(Path.ChangeExtension(Path.GetFileName(hint), ".ximg"));
                    if (texPath == null) continue;
                    string texExt = Path.GetExtension(texPath).ToLowerInvariant();
                    if (texExt == ".ximg" || texExt == "._ximg")
                    {
                        var img = XimgParser.Parse(texPath);
                        if (img.Payload.Length > 0) return img.Payload;
                    }
                    else if (texExt == ".dds")
                    {
                        return File.ReadAllBytes(texPath);
                    }
                }
            }
            catch { }
        }
        // direct texture name fallback
        string? direct = ResolveByName(Path.ChangeExtension(matLeaf, ".ximg")) ?? ResolveByName(Path.ChangeExtension(matLeaf, "._ximg"));
        if (direct != null)
        {
            try { return XimgParser.Parse(direct).Payload; } catch { }
        }
        return null;
    }

    public LoadedMeshData? LoadMeshByName(string? meshName)
    {
        string? path = ResolveByName(meshName);
        if (path == null) return null;
        return LoadMeshFromPath(path);
    }

    public LoadedMeshData? LoadMeshFromPath(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        XmshData mesh;
        if (ext == ".xact" || ext == "._xmac")
            mesh = ToXmshData(XactGeometryParser.Parse(path));
        else
            mesh = XmshParser.Parse(path);
        var data = new LoadedMeshData { SourceName = path };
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
