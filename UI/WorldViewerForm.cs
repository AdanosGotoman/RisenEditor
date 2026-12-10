using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using GenomeWorldEditor.Code.World;

namespace GenomeWorldEditor.UI
{
    /// <summary>
    /// World viewer ported from genome-re Android/Desktop world loading logic.
    /// Uses GenomeWorldEditor.Code.World (NodeFile/SecDat/WorldFile/WorldIndex/LrentdatExtractor).
    /// Rendering is still handled by the existing GenomeWorldEditor DX pipeline when available.
    /// </summary>
    public class WorldViewerForm : Form
    {
        private readonly TextBox _log = new TextBox();
        private readonly TreeView _tree = new TreeView();
        private readonly ListView _list = new ListView();
        private readonly SplitContainer _split = new SplitContainer();
        private readonly SplitContainer _right = new SplitContainer();
        private readonly ToolStrip _tools = new ToolStrip();
        private readonly WorldIndex _index = new WorldIndex();
        private WorldFile _world;

        public WorldViewerForm()
        {
            Text = "World Viewer (ported)";
            Width = 1200;
            Height = 800;

            _tools.Items.Add("Open world/node/lrentdat", null, (s,e)=>OpenWorldFile());
            _tools.Items.Add("Open secdat", null, (s,e)=>OpenSec());
            _tools.Items.Add("Index folder", null, (s,e)=>IndexFolder());
            _tools.Items.Add("Save world bytes", null, (s,e)=>SaveWorld());
            _tools.Dock = DockStyle.Top;

            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.Dock = DockStyle.Fill;
            _log.Font = new System.Drawing.Font("Consolas", 9);

            _tree.Dock = DockStyle.Fill;
            _tree.AfterSelect += (s,e)=>ShowNode(e.Node);

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.Columns.Add("Name", 260);
            _list.Columns.Add("Type", 120);
            _list.Columns.Add("Info", 700);

            _split.Dock = DockStyle.Fill;
            _split.SplitterDistance = 350;
            _split.Panel1.Controls.Add(_tree);

            _right.Dock = DockStyle.Fill;
            _right.Orientation = Orientation.Horizontal;
            _right.SplitterDistance = 420;
            _right.Panel1.Controls.Add(_list);
            _right.Panel2.Controls.Add(_log);
            _split.Panel2.Controls.Add(_right);

            Controls.Add(_split);
            Controls.Add(_tools);
        }

        private void Log(string msg)
        {
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
        }

        private void OpenWorldFile()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "World/entity files (*.node;*.lrentdat;*.lrent)|*.node;*.lrentdat;*.lrent|All files (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    byte[] data = File.ReadAllBytes(dlg.FileName);
                    _world = WorldFile.Open(data, dlg.FileName);
                    _tree.Nodes.Clear();
                    TreeNode root = _tree.Nodes.Add(Path.GetFileName(dlg.FileName));
                    root.Tag = _world;
                    foreach (WorldFile.Entity ent in _world.Ents)
                    {
                        TreeNode n = root.Nodes.Add(string.IsNullOrEmpty(ent.Name) ? ("Entity " + ent.Index) : ent.Name);
                        n.Tag = ent;
                    }
                    root.Expand();
                    Log("Opened world: " + dlg.FileName + " entities=" + _world.Ents.Count + " links=" + _world.Links.Count + " table=" + _world.Table.Count + " lrent=" + _world.IsLrent);
                    // also try node refs for .node
                    if (string.Equals(Path.GetExtension(dlg.FileName), ".node", StringComparison.OrdinalIgnoreCase))
                    {
                        NodeFile nf = NodeFile.Read(data);
                        Log("Node refs: mesh=" + nf.MeshRefs.Count + " spt=" + nf.SptRefs.Count);
                        TreeNode refs = root.Nodes.Add("NodeRefs");
                        foreach (NodeFile.MeshRef mr in nf.MeshRefs)
                        {
                            TreeNode mn = refs.Nodes.Add("Mesh: " + mr.MeshFileName);
                            mn.Tag = mr;
                        }
                        foreach (NodeFile.SptRef sr in nf.SptRefs)
                        {
                            TreeNode sn = refs.Nodes.Add("SPT: " + sr.SptFileName);
                            sn.Tag = sr;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("Open failed: " + ex);
                    MessageBox.Show(this, ex.Message, "World open failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OpenSec()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "Sector files (*.secdat;*.sec)|*.secdat;*.sec|All files (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    byte[] data = File.ReadAllBytes(dlg.FileName);
                    SecDat sec = SecDat.Read(data);
                    _tree.Nodes.Clear();
                    TreeNode root = _tree.Nodes.Add(Path.GetFileName(dlg.FileName));
                    root.Tag = sec;
                    TreeNode nodes = root.Nodes.Add("Nodes (" + sec.NodeFiles.Count + ")");
                    foreach (string n in sec.NodeFiles) nodes.Nodes.Add(n).Tag = n;
                    TreeNode lr = root.Nodes.Add("Lrentdats (" + sec.LrentdatFiles.Count + ")");
                    foreach (string n in sec.LrentdatFiles) lr.Nodes.Add(n).Tag = n;
                    root.Expand();
                    Log("Opened secdat: " + dlg.FileName + " version=" + sec.Version + " nodes=" + sec.NodeFiles.Count + " lrentdats=" + sec.LrentdatFiles.Count);
                }
                catch (Exception ex)
                {
                    Log("Sec open failed: " + ex);
                    MessageBox.Show(this, ex.Message, "Sec open failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void IndexFolder()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select folder with .secdat/.node/.lrentdat";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    _index.Clear();
                    int secCount = 0, nodeCount = 0, lrentCount = 0;
                    string[] files = Directory.GetFiles(dlg.SelectedPath, "*.*", SearchOption.AllDirectories);
                    foreach (string file in files)
                    {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        try
                        {
                            if (ext == ".secdat" || ext == ".sec")
                            {
                                SecDat sec = SecDat.Read(File.ReadAllBytes(file));
                                secCount++;
                                // index referenced node/lrentdat names if files exist nearby
                                foreach (string n in sec.NodeFiles)
                                {
                                    string p = FindSibling(file, n);
                                    if (p != null) { IndexNode(p); nodeCount++; }
                                }
                                foreach (string n in sec.LrentdatFiles)
                                {
                                    string p = FindSibling(file, n);
                                    if (p != null) { IndexLrent(p); lrentCount++; }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log("Index skip " + file + ": " + ex.Message);
                        }
                    }
                    Log("Index done. sec=" + secCount + " nodeIndexed=" + nodeCount + " lrentIndexed=" + lrentCount + " instances=" + _index.Instances.Count + " cells=" + _index.Cells.Count);
                    TreeNode root = _tree.Nodes.Add("Index: " + dlg.SelectedPath);
                    root.Tag = _index;
                    root.Nodes.Add("Instances: " + _index.Instances.Count);
                    root.Nodes.Add("Cells: " + _index.Cells.Count);
                    root.Expand();
                }
                catch (Exception ex)
                {
                    Log("Index failed: " + ex);
                    MessageBox.Show(this, ex.Message, "Index failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string FindSibling(string baseFile, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string dir = Path.GetDirectoryName(baseFile);
            string p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
            // try common dirs up
            string cur = dir;
            for (int i = 0; i < 4 && cur != null; i++)
            {
                string p2 = Path.Combine(cur, name);
                if (File.Exists(p2)) return p2;
                cur = Path.GetDirectoryName(cur);
            }
            return null;
        }

        private void IndexNode(string path)
        {
            if (!_index.IndexedFiles.Add(path)) return;
            byte[] data = File.ReadAllBytes(path);
            NodeFile nf = NodeFile.Read(data);
            foreach (NodeFile.MeshRef mr in nf.MeshRefs)
            {
                _index.Add(new WorldIndex.Inst(path, mr.MeshFileName, mr.WorldMatrix, false, mr.EntityName, Path.GetFileName(path)));
            }
        }

        private void IndexLrent(string path)
        {
            if (!_index.IndexedFiles.Add(path)) return;
            byte[] data = File.ReadAllBytes(path);
            List<LrentdatExtractor.EntityRef> refs = LrentdatExtractor.ExtractRefs(data);
            foreach (LrentdatExtractor.EntityRef r in refs)
            {
                if (!string.IsNullOrEmpty(r.MeshFile)) _index.Add(new WorldIndex.Inst(path, r.MeshFile, r.WorldMatrix, false, r.EntityName, Path.GetFileName(path)));
                if (!string.IsNullOrEmpty(r.ActorFile)) _index.Add(new WorldIndex.Inst(path, r.ActorFile, r.WorldMatrix, true, r.EntityName, Path.GetFileName(path)));
            }
        }

        private void SaveWorld()
        {
            if (_world == null) { MessageBox.Show(this, "No world loaded"); return; }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "World files (*.node;*.lrentdat)|*.node;*.lrentdat|All files (*.*)|*.*";
                dlg.FileName = Path.GetFileName(_world.Path);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    byte[] bytes = _world.Bytes();
                    File.WriteAllBytes(dlg.FileName, bytes);
                    Log("Saved world: " + dlg.FileName + " bytes=" + bytes.Length);
                }
                catch (Exception ex)
                {
                    Log("Save failed: " + ex);
                    MessageBox.Show(this, ex.Message, "Save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ShowNode(TreeNode node)
        {
            _list.Items.Clear();
            if (node == null || node.Tag == null) return;
            object tag = node.Tag;
            WorldFile wf = tag as WorldFile;
            if (wf != null)
            {
                foreach (WorldFile.Entity ent in wf.Ents) AddEntity(ent);
                return;
            }
            WorldFile.Entity e = tag as WorldFile.Entity;
            if (e != null) { AddEntity(e); return; }
            NodeFile.MeshRef mr = tag as NodeFile.MeshRef;
            if (mr != null) { AddRow(mr.MeshFileName, "MeshRef", "entity=" + mr.EntityName + " matOff=" + mr.MatrixOffset); return; }
            NodeFile.SptRef sr = tag as NodeFile.SptRef;
            if (sr != null) { AddRow(sr.SptFileName, "SptRef", "entity=" + sr.EntityName + " matOff=" + sr.MatrixOffset); return; }
            SecDat sec = tag as SecDat;
            if (sec != null)
            {
                AddRow(Path.GetFileName(sec.ToString()), "SecDat", "version=" + sec.Version + " nodes=" + sec.NodeFiles.Count + " lrentdats=" + sec.LrentdatFiles.Count);
                return;
            }
            string s = tag as string;
            if (s != null) AddRow(s, "Ref", "");
        }

        private void AddEntity(WorldFile.Entity ent)
        {
            string pos = ent.World != null && ent.World.Length >= 16 ? (ent.World[12].ToString("F2") + ", " + ent.World[13].ToString("F2") + ", " + ent.World[14].ToString("F2")) : "";
            AddRow(string.IsNullOrEmpty(ent.Name) ? ("Entity " + ent.Index) : ent.Name, "Entity", "pos=" + pos + " classes=" + ent.Classes.Count + " mesh=" + (ent.Mesh ?? ""));
        }

        private void AddRow(string name, string type, string info)
        {
            ListViewItem it = new ListViewItem(name ?? "");
            it.SubItems.Add(type ?? "");
            it.SubItems.Add(info ?? "");
            _list.Items.Add(it);
        }
    }
}
