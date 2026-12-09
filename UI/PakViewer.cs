using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Forms;
using GameLibrary;
using GameLibrary.IO;
using GenomeWorldEditor.Code;
using GenomeWorldEditor.Code.Loader;
using GenomeWorldEditor.Code.Renderer;
using GenomeWorldEditor.Code.GenomeTypes;

namespace GenomeWorldEditor.UI
{
    /// <summary>
    /// PAK viewer. G3V0 read path ported from genome-re/android-pak (Pak.java / PakViewer.java).
    /// </summary>
    public partial class PakViewer : Form
    {
        Form1 DA;
        private byte[] _currentArchiveBytes;
        private G3PakArchive _currentPak;
        private string _currentPakPath = string.Empty;
        private readonly StringBuilder _log = new StringBuilder();

        public PakViewer(Form1 P)
        {
            DA = P;
            InitializeComponent();
            this.openFileDialog1.RestoreDirectory = true;
            this.Show(P);
            AppendLog("app started; no archive opened yet");
        }

        private void öffnenToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string s = RegistryManager.getPakFolder();
            if (s == string.Empty)
                s = FileManager.g_pGamepath;
            openFileDialog1.Filter = "Pak files (*.pak;*.p00;*.p01;*.p02;*.p03;*.mod)|*.pak;*.p00;*.p01;*.p02;*.p03;*.mod|All files (*.*)|*.*";
            openFileDialog1.InitialDirectory = s;
            this.openFileDialog1.ShowDialog();
        }

        private void openFileDialog1_FileOk(object sender, CancelEventArgs e)
        {
            if (e.Cancel)
                return;
            string fname = openFileDialog1.FileName;
            RegistryManager.setPakFolder(new System.IO.FileInfo(fname).Directory.FullName);
            LoadPak(fname);
        }

        private void LoadPak(string fname)
        {
            AppendLog("=== OPEN BEGIN ===");
            AppendLog("path=" + fname);
            try
            {
                byte[] bytes = File.ReadAllBytes(fname);
                AppendLog("readAll OK inputBytes=" + bytes.Length);
                _currentArchiveBytes = bytes;
                _currentPakPath = fname;

                List<string> pakLog = new List<string>();
                G3PakArchive pak = G3PakArchive.Read(bytes, pakLog);
                _currentPak = pak;
                for (int i = 0; i < pakLog.Count; i++)
                    AppendLog("  " + pakLog[i]);

                treeView1.BeginUpdate();
                treeView1.Nodes.Clear();
                TreeNode root = treeView1.Nodes.Add(System.IO.Path.GetFileName(fname));
                root.Tag = new PakNodeTag(null, true);

                long totalSize = 0;
                long totalPacked = 0;
                int zlib = 0;
                int stored = 0;
                int encrypted = 0;
                Dictionary<string, TreeNode> dirs = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
                dirs[string.Empty] = root;

                for (int i = 0; i < pak.Entries.Count; i++)
                {
                    G3PakArchive.Entry ent = pak.Entries[i];
                    totalSize += ent.Size;
                    totalPacked += ent.PackedSize;
                    if (ent.Compression == 2) zlib++; else if (ent.Compression == 0) stored++;
                    if (ent.Encryption != 0) encrypted++;

                    string name = ent.Name.Replace('\\', '/');
                    int slash = name.LastIndexOf('/');
                    string dir = slash >= 0 ? name.Substring(0, slash) : string.Empty;
                    string leaf = slash >= 0 ? name.Substring(slash + 1) : name;
                    TreeNode parent = EnsureDirNode(root, dirs, dir);
                    TreeNode node = parent.Nodes.Add(leaf + "  |  size=" + ent.Size + " packed=" + ent.PackedSize + " off=" + ent.Offset + " comp=" + CompName(ent.Compression));
                    node.Tag = new PakNodeTag(ent, false);
                }

                root.Expand();
                treeView1.EndUpdate();

                AppendLog("SUMMARY entries=" + pak.Entries.Count + " totalSize=" + totalSize + " totalPacked=" + totalPacked +
                          " stored=" + stored + " zlib=" + zlib + " encrypted=" + encrypted);
                AppendLog("=== OPEN OK ===");
            }
            catch (Exception ex)
            {
                _currentArchiveBytes = null;
                _currentPak = null;
                _currentPakPath = string.Empty;
                treeView1.Nodes.Clear();
                AppendLog("=== OPEN FAIL ===");
                AppendLog("error class=" + ex.GetType().FullName);
                AppendLog("error message=" + ex.Message);
                MessageBox.Show(this, "Open failed: " + ex.Message, "G3Pak", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static TreeNode EnsureDirNode(TreeNode root, Dictionary<string, TreeNode> dirs, string dir)
        {
            if (string.IsNullOrEmpty(dir)) return root;
            TreeNode existing;
            if (dirs.TryGetValue(dir, out existing)) return existing;

            int slash = dir.LastIndexOf('/');
            string parentDir = slash >= 0 ? dir.Substring(0, slash) : string.Empty;
            string leaf = slash >= 0 ? dir.Substring(slash + 1) : dir;
            TreeNode parent = EnsureDirNode(root, dirs, parentDir);
            TreeNode node = parent.Nodes.Add(leaf);
            node.Tag = new PakNodeTag(null, true);
            dirs[dir] = node;
            return node;
        }

        private static string CompName(uint c)
        {
            if (c == 0) return "stored";
            if (c == 2) return "zlib";
            return "unknown(" + c + ")";
        }

        private void button1_Click(object sender, EventArgs e)
        {
            TreeNode t1 = treeView1.SelectedNode;
            if (t1 == null)
                return;
            DialogResult dr = folderBrowserDialog1.ShowDialog(this);
            if (dr == DialogResult.Abort || dr == DialogResult.Cancel || dr == DialogResult.No)
                return;
            string bpath = folderBrowserDialog1.SelectedPath;
            try
            {
                ExportNode(t1, bpath);
                AppendLog("extract OK -> " + bpath);
            }
            catch (Exception ex)
            {
                AppendLog("extract FAIL: " + ex.Message);
                MessageBox.Show(this, "Extract failed: " + ex.Message, "G3Pak", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ExportNode(TreeNode node, string basePath)
        {
            PakNodeTag tag = node.Tag as PakNodeTag;
            if (tag == null || tag.IsDirectory)
            {
                string dir = System.IO.Path.Combine(basePath, SafeLeaf(node.Text));
                Directory.CreateDirectory(dir);
                foreach (TreeNode child in node.Nodes)
                    ExportNode(child, dir);
                return;
            }

            if (_currentPak == null || _currentArchiveBytes == null)
                throw new InvalidOperationException("No archive opened");
            byte[] data = _currentPak.ReadEntry(tag.Entry, _currentArchiveBytes);
            Directory.CreateDirectory(basePath);
            string outPath = System.IO.Path.Combine(basePath, SafeLeaf(GetEntryLeafName(tag.Entry.Name)));
            File.WriteAllBytes(outPath, data);
            AppendLog("READ ENTRY OK name='" + tag.Entry.Name + "' in=" + tag.Entry.PackedSize + " out=" + data.Length +
                      " comp=" + CompName(tag.Entry.Compression) + " enc=" + tag.Entry.Encryption);
        }

        private static string GetEntryLeafName(string name)
        {
            string n = name.Replace('\\', '/');
            int slash = n.LastIndexOf('/');
            return slash >= 0 ? n.Substring(slash + 1) : n;
        }

        private static string SafeLeaf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "_";
            // Tree node text may contain " | size=..." suffix for files.
            int sep = name.IndexOf("  |  ", StringComparison.Ordinal);
            if (sep >= 0) name = name.Substring(0, sep);
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        private void treeView1_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            // Keep legacy preview hooks for files already known to FileManager.
            try
            {
                EFile _F = FileManager.GetFile(e.Node.Text);
                if (_F != null && !_F.IsDirectory && _F.IsOpenable)
                {
                    if (_F.Name.EndsWith("._xmac") || _F.Name.EndsWith("._xmsh"))
                    {
                        GameLibrary.Objekte.GraphicNode gn = DA.Device.Content.LoadModelFromFile(_F.Name, false);
                        DA.createModelViewer(gn);
                    }
                    else if (_F.Name.EndsWith("._ximg"))
                    {
                        ShaderResourceTexture s = new ShaderResourceTexture(_F.Name, DA.Device);
                        DA.createImageViewer(s);
                    }
                }
            }
            catch
            {
                // Standalone G3V0 mode: ignore legacy preview failures.
            }
        }

        private void treeView1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C && treeView1.SelectedNode != null)
            {
                PakNodeTag tag = treeView1.SelectedNode.Tag as PakNodeTag;
                string text = (tag != null && tag.Entry != null) ? tag.Entry.Name : treeView1.SelectedNode.Text;
                try { Clipboard.SetText(text); }
                catch { }
            }
        }

        private void AppendLog(string msg)
        {
            string line = "[G3PAK] " + msg;
            System.Diagnostics.Debug.WriteLine(line);
            _log.AppendLine(line);
        }

        private sealed class PakNodeTag
        {
            public readonly G3PakArchive.Entry Entry;
            public readonly bool IsDirectory;
            public PakNodeTag(G3PakArchive.Entry entry, bool isDirectory)
            {
                Entry = entry;
                IsDirectory = isDirectory;
            }
        }
    }
}
