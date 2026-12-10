using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    public static class XmshObjExporter
    {
        public static void WriteObj(XmshData mesh, string objPath)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (objPath == null) throw new ArgumentNullException(nameof(objPath));
            string mtlName = Path.GetFileNameWithoutExtension(objPath) + ".mtl";
            using (var sw = new StreamWriter(objPath, false, Encoding.ASCII))
            {
                sw.WriteLine("# exported by GenomeWorldEditor.Dx11.Formats");
                sw.WriteLine("mtllib " + mtlName);
                int vBase = 1;
                int vtBase = 1;
                for (int si = 0; si < mesh.SubMeshes.Count; si++)
                {
                    XmshData.SubMesh sm = mesh.SubMeshes[si];
                    sw.WriteLine("g sub_" + si);
                    sw.WriteLine("usemtl " + Sanitize(sm.MaterialName, si));

                    int vCount = sm.Positions.Count / 3;
                    for (int i = 0; i < vCount; i++)
                    {
                        int o = i * 3;
                        sw.WriteLine("v " + F(sm.Positions[o]) + " " + F(sm.Positions[o + 1]) + " " + F(sm.Positions[o + 2]));
                    }
                    int vtCount = sm.Uvws.Count / 3;
                    for (int i = 0; i < vtCount; i++)
                    {
                        int o = i * 3;
                        // OBJ vt uses u,v
                        sw.WriteLine("vt " + F(sm.Uvws[o]) + " " + F(sm.Uvws[o + 1]));
                    }
                    bool hasUv = vtCount == vCount && vtCount > 0;
                    for (int i = 0; i + 2 < sm.Indices.Count; i += 3)
                    {
                        uint a = sm.Indices[i] + (uint)vBase;
                        uint b = sm.Indices[i + 1] + (uint)vBase;
                        uint c = sm.Indices[i + 2] + (uint)vBase;
                        if (hasUv)
                        {
                            uint ta = sm.Indices[i] + (uint)vtBase;
                            uint tb = sm.Indices[i + 1] + (uint)vtBase;
                            uint tc = sm.Indices[i + 2] + (uint)vtBase;
                            sw.WriteLine("f " + a + "/" + ta + " " + b + "/" + tb + " " + c + "/" + tc);
                        }
                        else
                        {
                            sw.WriteLine("f " + a + " " + b + " " + c);
                        }
                    }
                    vBase += vCount;
                    if (hasUv) vtBase += vtCount;
                }
            }
            using (var sw = new StreamWriter(Path.Combine(Path.GetDirectoryName(objPath) ?? ".", mtlName), false, Encoding.ASCII))
            {
                sw.WriteLine("# exported by GenomeWorldEditor.Dx11.Formats");
                for (int si = 0; si < mesh.SubMeshes.Count; si++)
                {
                    string name = Sanitize(mesh.SubMeshes[si].MaterialName, si);
                    sw.WriteLine("newmtl " + name);
                    sw.WriteLine("Kd 0.8 0.8 0.8");
                    sw.WriteLine("Ka 0.1 0.1 0.1");
                    sw.WriteLine("d 1.0");
                }
            }
        }

        private static string Sanitize(string name, int i)
        {
            if (string.IsNullOrWhiteSpace(name)) return "mat_" + i;
            var sb = new StringBuilder(name.Length);
            for (int k = 0; k < name.Length; k++)
            {
                char c = name[k];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            string s = sb.ToString().Trim('_');
            return s.Length == 0 ? "mat_" + i : s;
        }

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
