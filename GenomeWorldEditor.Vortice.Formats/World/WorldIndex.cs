using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.World
{
/// <summary>Spatial index of world instances (10 km G3 sector grid).</summary>
public sealed class WorldIndex
{
    public const float Cell = 10000f;
    static bool IsFiniteFLocal(float v){ return !float.IsNaN(v) && !float.IsInfinity(v); }

    public static bool SaneCoord(float v) { return IsFiniteFLocal(v) && Math.Abs(v) <= 500000f; }
        public static bool SanePos(float x, float y, float z) { return SaneCoord(x) && SaneCoord(y) && SaneCoord(z); }

    public sealed class Inst
    {
        public string FileUri = "";
        public string Ref = "";
        public float[] WorldMatrix;
        public bool Actor;
        public bool SpeedTree;
        public string EntityName = "";
        public string SecName = "";
        public string Guid = "";
        public float Cx, Cy, Cz;
        public bool HasPos;

        public Inst(string fileUri, string refName, float[] wm, bool actor, string entityName, string secName)
            : this(fileUri, refName, wm, actor, false, entityName, secName, "") { }

        public Inst(string fileUri, string refName, float[] wm, bool actor, bool speedtree, string entityName, string secName, string guid)
        {
            FileUri = fileUri;
            Ref = refName;
            WorldMatrix = wm;
            Actor = actor;
            SpeedTree = speedtree;
            EntityName = entityName;
            SecName = secName;
            Guid = guid == null ? "" : guid;
            if (wm != null && wm.Length >= 16) { Cx = wm[12]; Cy = wm[13]; Cz = wm[14]; HasPos = true; }
        }

        public long CellKey() { return WorldIndex.CellKey(Cx, Cy); }
    }

    private readonly Dictionary<long, List<Inst>> _cells = new Dictionary<long, List<Inst>>();
    private readonly HashSet<string> _indexedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly List<Inst> Instances = new List<Inst>();
    public Dictionary<long, List<Inst>> Cells { get { return _cells; } }
    public HashSet<string> IndexedFiles { get { return _indexedFiles; } }
    public int TotalInst;
    public float MinX = float.MaxValue, MinY = float.MaxValue, MinZ = float.MaxValue;
    public float MaxX = -float.MaxValue, MaxY = -float.MaxValue, MaxZ = -float.MaxValue;

    public static long CellKey(float x, float yNorth)
    {
        int ix = (int)Math.Floor((double)(x / Cell));
        int iz = (int)Math.Floor((double)(yNorth / Cell));
        return ((long)ix << 32) ^ (uint)iz;
    }

    public static int CellRange(float cx, float cy, float radius, long[] output)
    {
        int x0 = (int)Math.Floor((double)((cx - radius) / Cell));
        int x1 = (int)Math.Floor((double)((cx + radius) / Cell));
        int z0 = (int)Math.Floor((double)((cy - radius) / Cell));
        int z1 = (int)Math.Floor((double)((cy + radius) / Cell));
        int n = 0;
        for (int ix = x0; ix <= x1 && n < output.Length; ix++)
            for (int iz = z0; iz <= z1 && n < output.Length; iz++)
                output[n++] = ((long)ix << 32) ^ (uint)iz;
        return n;
    }

    public void Add(Inst i)
    {
        if (i == null || !i.HasPos || !SanePos(i.Cx, i.Cy, i.Cz)) return;
        lock (_cells)
        {
            long k = i.CellKey();
            List<Inst> list;
                    if (!_cells.TryGetValue(k, out list)) { list = new List<Inst>(); _cells[k] = list; }
            list.Add(i);
                    Instances.Add(i);
            TotalInst++;
            if (i.Cx < MinX) MinX = i.Cx;
            if (i.Cx > MaxX) MaxX = i.Cx;
            if (i.Cy < MinY) MinY = i.Cy;
            if (i.Cy > MaxY) MaxY = i.Cy;
            if (i.Cz < MinZ) MinZ = i.Cz;
            if (i.Cz > MaxZ) MaxZ = i.Cz;
        }
    }

    public void Clear()
    {
        lock (_cells)
        {
            _cells.Clear();
            _indexedFiles.Clear();
            Instances.Clear();
            TotalInst = 0;
            MinX = MinY = MinZ = float.MaxValue;
            MaxX = MaxY = MaxZ = -float.MaxValue;
        }
    }

    public List<Inst> GetCell(long k)
    {
        lock (_cells) { List<Inst> l; return _cells.TryGetValue(k, out l) ? l : null; }
    }

    public List<KeyValuePair<long, List<Inst>>> CellsSnapshot()
    {
        lock (_cells) return _cells.ToList();
    }

    public bool TryAddFile(string key)
    {
        lock (_cells) return _indexedFiles.Add(key);
    }

    public bool HasFile(string key)
    {
        lock (_cells) return _indexedFiles.Contains(key);
    }
}
}
