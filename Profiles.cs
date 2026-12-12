// 方案管理。只读写已保存的任务参数，不注册热键，不移动光标。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace ClickTimer
{
    internal sealed class Profiles : Form
    {
        private readonly AppSettings settings;
        private readonly ListView list = new ListView();
        private readonly ImageList spacing = new ImageList();
        private readonly Label detail, empty;
        private readonly Button save, rename, remove, load;
        private string loaded;

        // 没有加载方案时返回 null。对方案库的增删、改名即时保存。
        public static string Manage(IWin32Window owner, AppSettings settings, bool canSave = true)
        {
            using (Profiles f = new Profiles(settings, canSave))
            {
                f.ShowDialog(owner);
                return f.loaded;
            }
        }

        private Profiles(AppSettings data, bool canSave)
        {
            settings = data;
            SuspendLayout();
            Setup(this, "管理方案", 532, 388);
            Caption(this, canSave ? "方案包含坐标、时间和保护设置。" : "当前设置不完整，仍可载入已保存的方案。",
                20, 16, 338, 34);
            save = Command(this, "保存当前设置…", 376, 16, 136, false);
            save.Enabled = canSave;
            save.Click += delegate { EditName(false); };

            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Bounds = new Rectangle(20, 65, 492, 180);
            list.AccessibleName = "已保存的方案";
            list.ShowItemToolTips = true;
            list.SmallImageList = spacing;
            Disposed += delegate { spacing.Dispose(); };
            list.Columns.Add("方案名称");
            list.Columns.Add("首次延迟", 100, HorizontalAlignment.Right);
            list.Columns.Add("点击间隔", 100, HorizontalAlignment.Right);
            list.SelectedIndexChanged += delegate { ShowSelection(); };
            list.ItemActivate += delegate { Apply(); };
            list.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F2 && rename.Enabled) { e.SuppressKeyPress = true; EditName(true); }
                else if (e.KeyCode == Keys.Delete && remove.Enabled) { e.SuppressKeyPress = true; DeletePlan(); }
            };
            list.ClientSizeChanged += delegate { AdjustColumns(); };
            Controls.Add(list);

            empty = Caption(this, "暂无方案。设置好点位和时间后，可在这里保存。", 22, 66, 488, 178);
            empty.TextAlign = ContentAlignment.MiddleCenter;
            detail = Caption(this, "", 20, 251, 492, 62);
            detail.AccessibleName = "选中方案的详细设置";
            Panel rule = new Panel { Bounds = new Rectangle(0, 319, 532, 1), BackColor = Theme.Line };
            Controls.Add(rule);
            rename = Command(this, "重命名…", 20, 337, 92, false);
            rename.Click += delegate { EditName(true); };
            remove = Command(this, "删除", 122, 337, 74, false);
            remove.Click += delegate { DeletePlan(); };
            Button close = Command(this, "关闭", 316, 337, 78, false);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            load = Command(this, "载入方案", 404, 337, 108, true);
            load.Click += delegate { Apply(); };
            AcceptButton = load;
            ResumeLayout(true);
            Shown += delegate
            {
                spacing.ImageSize = new Size(1, Math.Min(256, Math.Max(24, list.Font.Height * 3 / 2)));
                Reload(null);
                if (list.Items.Count > 0) list.Focus();
                else if (save.Enabled) save.Focus();
                else close.Focus();
            };
        }

        private void AdjustColumns()
        {
            if (list.Columns.Count < 3 || list.ClientSize.Width <= 0) return;
            int w = list.ClientSize.Width;
            int time = Math.Max(1, (int)Math.Round(w * 0.23));
            list.Columns[0].Width = Math.Max(1, w - time * 2 - 4);
            list.Columns[1].Width = list.Columns[2].Width = time;
        }

        private static void Setup(Form f, string title, int width, int height)
        {
            f.Text = title;
            f.Font = new Font(Theme.FontName, 9.5F);
            f.ForeColor = Theme.Ink;
            f.BackColor = Color.White;
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.ShowIcon = f.MinimizeBox = f.MaximizeBox = f.ShowInTaskbar = false;
            f.AutoScaleDimensions = new SizeF(96F, 96F);
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(width, height);
        }

        private static Label Caption(Control host, string text, int x, int y, int w, int h)
        {
            Label lbl = new Label { Bounds = new Rectangle(x, y, w, h), Text = text,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Sub, UseMnemonic = false };
            host.Controls.Add(lbl);
            return lbl;
        }

        private static Button Command(Control host, string text, int x, int y, int w, bool primary)
        {
            ActionButton b = new ActionButton(text, null, primary ? "main" : "box");
            b.Bounds = new Rectangle(x, y, w, 34);
            b.SizeChanged += delegate { b.Factor = Math.Max(1f, b.Height / 34f); };
            host.Controls.Add(b);
            return b;
        }

        private string Current
        {
            get { return list.SelectedItems.Count == 1 ? list.SelectedItems[0].Text : null; }
        }

        private void Reload(string name)
        {
            list.BeginUpdate();
            ListViewItem focus = null;
            try
            {
                list.Items.Clear();
                foreach (KeyValuePair<string, ClickPlan> item in settings.Plans)
                {
                    ClickPlan p = item.Value;
                    ListViewItem row = new ListViewItem(new string[] { item.Key,
                        p.Delay.ToString("0.000", CultureInfo.InvariantCulture) + " 秒",
                        p.Interval.ToString("0.000", CultureInfo.InvariantCulture) + " 秒" });
                    row.ToolTipText = item.Key;
                    row.Tag = p;
                    list.Items.Add(row);
                    if (focus == null || String.Equals(item.Key, name, StringComparison.OrdinalIgnoreCase)) focus = row;
                }
            }
            finally { list.EndUpdate(); }
            empty.Visible = focus == null;
            list.Visible = focus != null;
            if (focus != null)
            {
                focus.Selected = focus.Focused = true;
                focus.EnsureVisible();
                AdjustColumns();
            }
            ShowSelection();
        }

        private static string Position(Point? p)
        {
            return p.HasValue ? "(" + p.Value.X + ", " + p.Value.Y + ")" : "未设置";
        }

        private void ShowSelection()
        {
            bool selected = Current != null;
            rename.Enabled = remove.Enabled = load.Enabled = selected;
            if (!selected) { detail.Text = ""; return; }
            ClickPlan p = (ClickPlan)list.SelectedItems[0].Tag;
            detail.Text = "第一次 " + Position(p.First) + "   第二次 " + (p.UseSecond ? Position(p.Second) : "同一位置") +
                "   " + (p.KeepPosition ? "点击后保持原位" : "移至 " + Position(p.Away)) + Environment.NewLine +
                "目标窗口保护" + (p.ProtectTarget ? "已开启" : "已关闭") + "   最多允许迟到 " + p.MaxLateMs + " 毫秒";
        }

        private bool Confirm(string question)
        {
            return MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void EditName(bool renaming)
        {
            string old = Current;
            if (renaming && old == null) return;
            using (Form prompt = new Form())
            {
                prompt.SuspendLayout();
                Setup(prompt, renaming ? "重命名方案" : "保存当前设置", 414, 178);
                Caption(prompt, "方案名称", 20, 12, 374, 25);
                TextBox name = new TextBox { Bounds = new Rectangle(20, 43, 374, 26),
                    AccessibleName = "方案名称", Text = renaming ? old : "", MaxLength = 64 };
                prompt.Controls.Add(name);
                Label hint = Caption(prompt, "最长 64 个字符。", 20, 70, 374, 40);
                Button cancel = Command(prompt, "取消", 218, 126, 80, false);
                cancel.DialogResult = DialogResult.Cancel;
                prompt.CancelButton = cancel;
                Button ok = Command(prompt, renaming ? "重命名" : "保存", 308, 126, 86, true);
                prompt.AcceptButton = ok;
                ok.Click += delegate
                {
                    string key = name.Text.Trim();
                    string problem = AppSettings.CheckName(key);
                    if (problem == null)
                    {
                        if (renaming)
                        {
                            if (key == old) { prompt.Close(); return; }
                            if (settings.Has(key) && !String.Equals(old, key, StringComparison.OrdinalIgnoreCase))
                                problem = "该名称已存在，请换个名称。";
                            else
                            {
                                if (MessageBox.Show(prompt, "将“" + old + "”重命名为“" + key + "”？",
                                    prompt.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                                problem = settings.RenameOrDelete(old, key);
                            }
                        }
                        else
                        {
                            bool exists = settings.Has(key);
                            if (exists && MessageBox.Show(prompt, "方案“" + key + "”已存在。覆盖其设置？",
                                prompt.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                            problem = settings.StorePlan(key, exists);
                        }
                    }
                    if (problem != null)
                    {
                        if (problem.Length > 45) MessageBox.Show(prompt, problem, prompt.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        else { hint.Text = problem; hint.ForeColor = Theme.Red; }
                        name.SelectAll(); name.Focus();
                        return;
                    }
                    prompt.DialogResult = DialogResult.OK;
                };
                prompt.ResumeLayout(true);
                prompt.Shown += delegate { name.SelectAll(); name.Focus(); };
                if (prompt.ShowDialog(this) == DialogResult.OK) Reload(name.Text.Trim());
            }
        }

        private void DeletePlan()
        {
            string name = Current;
            if (name == null || !Confirm("删除方案“" + name + "”？当前窗口里的点位和时间将保留。")) return;
            string error = settings.RenameOrDelete(name, null);
            if (error == null) Reload(null);
            else MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Apply()
        {
            string name = Current;
            if (name == null) return;
            settings.ApplyPlan(name);
            loaded = name;
            DialogResult = DialogResult.OK;
        }
    }
}
