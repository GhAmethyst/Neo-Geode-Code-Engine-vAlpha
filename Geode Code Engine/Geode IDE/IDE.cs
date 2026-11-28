using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.Win32;
using GeodeLibrary = GeodeStandardLibrary.GeodeStandardLibrary;

namespace GeodeIDE
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string? initialFile = args.FirstOrDefault(argument =>
                !string.IsNullOrWhiteSpace(argument) &&
                new[] { ".ge", ".gem", ".kr" }.Contains(System.IO.Path.GetExtension(argument), StringComparer.OrdinalIgnoreCase));
            Application.Run(new GeodeIDEForm(initialFile));
        }
    }
    public enum TokenType { Identifier, Number, String, Symbol, Newline, Eof }
    public class Token
    {
        public TokenType Type { get; set; }
        public string Value { get; set; }
        public Token(TokenType type, string value) { Type = type; Value = value; }
    }
    public class GeodeLexer
    {
        public static List<Token> Tokenize(string source)
        {
            var tokens = new List<Token>();
            string pattern = @"(?<STRING>""[^""]*"")|(?<NUMBER>-?\d+(?:\.\d+)?)|(?<IDENTIFIER>[a-zA-Z_][a-zA-Z0-9_]*)|(?<SYMBOL>[{}();=+\-*/><&?!|.])";
            foreach (string line in source.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("#") || trimmed.StartsWith("//") || string.IsNullOrEmpty(trimmed)) continue;
                foreach (Match m in Regex.Matches(line, pattern))
                {
                    if (m.Groups["STRING"].Success) tokens.Add(new Token(TokenType.String, m.Value.Trim('"')));
                    else if (m.Groups["NUMBER"].Success) tokens.Add(new Token(TokenType.Number, m.Value));
                    else if (m.Groups["IDENTIFIER"].Success) tokens.Add(new Token(TokenType.Identifier, m.Value));
                    else if (m.Groups["SYMBOL"].Success) tokens.Add(new Token(TokenType.Symbol, m.Value));
                }
                tokens.Add(new Token(TokenType.Newline, "\n"));
            }
            tokens.Add(new Token(TokenType.Eof, "EOF"));
            return tokens;
        }
    }
    internal sealed class GeodeSettings
    {
        public string Language { get; set; } = "Français";
        public string Theme { get; set; } = "Sombre";
    }

    public class GeodeIDEForm : Form
    {
        private TabControl codeTabControl;
        private RichTextBox consoleBox;
        private RichTextBox variableExplorerBox;
        private ToolStrip? editorToolStrip;
        private SplitContainer? workspaceSplitter;
        private Panel? startPanel;
        private Button? openStartButton;
        private Button? newStartButton;
        private Button? settingsStartButton;
        private ToolStripButton? debugToolStripButton;
        private string currentLanguage = "Français";
        private string currentTheme = "Sombre";
        private System.Text.StringBuilder? activeScriptOutput;
        private const int MAX_TABS = 10;
        private bool isHighlighting = false;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, ref POINT lp);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

        private const int EM_GETSCROLLPOS = 0x03DD;
        private const int EM_SETSCROLLPOS = 0x03DE;

        private HashSet<string> activePresses = new HashSet<string>();

        public GeodeIDEForm(string? initialFile = null)
        {
            this.Text = "Geode IDE";
            string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "GeodeLogo.ico");
            this.Icon = new Icon(iconPath);
            LoadSettings();
            this.Size = new Size(1200, 750);
            this.StartPosition = FormStartPosition.CenterScreen;
            ToolStrip toolStrip = new ToolStrip();
            editorToolStrip = toolStrip;
            toolStrip.Items.Add(new ToolStripButton("▶ Exécuter", null, (s, e) => RunCode()));
            toolStrip.Items.Add(new ToolStripSeparator());
            debugToolStripButton = new ToolStripButton("🐞 Déboguer", null, (s, e) => DebugCode());
            toolStrip.Items.Add(debugToolStripButton);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(new ToolStripButton("📂 Ouvrir", null, (s, e) => OpenFile()));
            toolStrip.Items.Add(new ToolStripButton("💾 Enregistrer", null, (s, e) => SaveFile()));
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(new ToolStripButton("⚙ Bibliothèque", null, (s, e) => ShowStandardLibrary()));
            toolStrip.Items.Add(new ToolStripButton("▣ Compiler", null, (s, e) => CompileWithErrorHandling()));
            this.Controls.Add(toolStrip);
            ApplyLanguage();
            SplitContainer mainSplitter = new SplitContainer() { Dock = DockStyle.Fill, SplitterDistance = 750 };
            workspaceSplitter = mainSplitter;
            this.Controls.Add(mainSplitter);
            mainSplitter.BringToFront();
            Panel tabHeaderPanel = new Panel() { Dock = DockStyle.Fill };
            mainSplitter.Panel1.Controls.Add(tabHeaderPanel);
            codeTabControl = new TabControl() { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, Padding = new Point(18, 5) };
            codeTabControl.SelectedIndexChanged += (s, e) => UpdateWindowTitle();
            codeTabControl.DrawItem += (s, e) => {
                TabPage page = codeTabControl.TabPages[e.Index];
                Rectangle rect = codeTabControl.GetTabRect(e.Index);
                Color tabBackground = currentTheme == "Clair" ? Color.White : currentTheme == "Dracula" ? Color.FromArgb(50, 52, 66) : Color.FromArgb(45, 45, 48);
                Color tabForeground = currentTheme == "Clair" ? Color.FromArgb(35, 35, 35) : currentTheme == "Dracula" ? Color.FromArgb(248, 248, 242) : Color.White;
                using (Brush brush = new SolidBrush(tabBackground)) { e.Graphics.FillRectangle(brush, rect); }
                TextRenderer.DrawText(e.Graphics, page.Text, new Font("Consolas", 9), new Rectangle(rect.X + 6, rect.Y + 4, rect.Width - 22, rect.Height - 6), tabForeground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(e.Graphics, "×", new Font("Consolas", 11, FontStyle.Bold), new Rectangle(rect.Right - 20, rect.Y + 4, 16, 16), tabForeground, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            codeTabControl.MouseDown += (s, e) => {
                for (int i = 0; i < codeTabControl.TabPages.Count; i++)
                {
                    if (new Rectangle(codeTabControl.GetTabRect(i).Right - 20, codeTabControl.GetTabRect(i).Y + 4, 16, 16).Contains(e.Location))
                    {
                        if (codeTabControl.TabPages.Count > 1)
                        {
                            codeTabControl.TabPages.RemoveAt(i);
                            UpdateWindowTitle();
                        }
                        else
                        {
                            ShowStartPage();
                            UpdateWindowTitle();
                        }
                        break;
                    }
                }
            };
            tabHeaderPanel.Controls.Add(codeTabControl);
            Button newTabBtn = new Button() { Text = "+", Font = new Font("Consolas", 11, FontStyle.Bold), ForeColor = Color.White, BackColor = Color.FromArgb(45, 45, 48), FlatStyle = FlatStyle.Flat, Size = new Size(30, 24), Location = new Point(mainSplitter.Panel1.Width - 35, 2), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            newTabBtn.FlatAppearance.BorderSize = 0;
            newTabBtn.Click += (s, e) => NewFile();
            tabHeaderPanel.Controls.Add(newTabBtn);
            newTabBtn.BringToFront();
            SplitContainer rightSplitter = new SplitContainer() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 380 };
            mainSplitter.Panel2.Controls.Add(rightSplitter);
            GroupBox consoleGroup = new GroupBox() { Text = "Console / Compilateur", Dock = DockStyle.Fill };
            consoleBox = new RichTextBox() { Dock = DockStyle.Fill, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(30, 30, 30), ForeColor = Color.LightGreen, ReadOnly = true, TabStop = false };
            consoleBox.Text = GeodeLibrary.GetWelcomeMessage() + Environment.NewLine;
            consoleGroup.Controls.Add(consoleBox);
            rightSplitter.Panel1.Controls.Add(consoleGroup);
            GroupBox varGroup = new GroupBox() { Text = "Espace de travail / Variables", Dock = DockStyle.Fill };
            variableExplorerBox = new RichTextBox() { Dock = DockStyle.Fill, Font = new Font("Consolas", 9), BackColor = Color.FromArgb(240, 240, 240), ReadOnly = true, TabStop = false };
            variableExplorerBox.Text = " [Nom]       | [Type]  | [Valeur]\n ---------------------------------\n (aucune variable)";
            varGroup.Controls.Add(variableExplorerBox);
            rightSplitter.Panel2.Controls.Add(varGroup);

            mainSplitter.Visible = false;
            toolStrip.Visible = false;
            BuildStartPage();
            ApplyLanguage();
            ApplyThemeTo(this);

            this.KeyPreview = true;
            this.KeyDown += (s, e) => { if (e.KeyCode == Keys.F5) RunCode(); };
            Log("Geode IDE initialisé avec succès.");
            EnsureFileAssociations();
            if (!string.IsNullOrWhiteSpace(initialFile))
            {
                try
                {
                    OpenFilePath(initialFile);
                }
                catch (FormatException ex)
                {
                    Log(ex.Message, true);
                }
                catch (System.IO.IOException ex)
                {
                    Log($"Impossible d’ouvrir le fichier demandé : {ex.Message}", true);
                }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            RichTextBox? editor = GetCurrentEditor();
            if (editor != null && editor.Focused)
            {
                if (keyData == Keys.Tab)
                {
                    int sStart = editor.SelectionStart;
                    editor.SelectedText = "    ";
                    editor.SelectionStart = sStart + 4;
                    return true;
                }
                else if (keyData == (Keys.Shift | Keys.Tab))
                {
                    int selStart = editor.SelectionStart;
                    int lineIndex = editor.GetLineFromCharIndex(selStart);
                    int lineStart = editor.GetFirstCharIndexFromLine(lineIndex);
                    string lineText = editor.Lines[lineIndex];

                    int spacesToRemove = 0;
                    for (int i = 0; i < Math.Min(4, lineText.Length); i++)
                    {
                        if (lineText[i] == ' ') spacesToRemove++;
                        else if (lineText[i] == '\t') { spacesToRemove = 1; break; }
                        else break;
                    }

                    if (spacesToRemove > 0)
                    {
                        editor.Select(lineStart, spacesToRemove);
                        editor.SelectedText = "";
                        editor.SelectionStart = Math.Max(lineStart, selStart - spacesToRemove);
                    }
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void UpdateVariableExplorer(Dictionary<string, object> vars, Dictionary<string, string> varTypes)
        {
            if (variableExplorerBox.InvokeRequired)
            {
                variableExplorerBox.Invoke(new Action(() => UpdateVariableExplorer(vars, varTypes)));
                return;
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(" [Nom]       | [Type]  | [Valeur]");
            sb.AppendLine(" ---------------------------------");
            if (vars.Count == 0)
            {
                sb.AppendLine(" (aucune variable)");
            }
            else
            {
                foreach (var pair in vars)
                {
                    string typeName = varTypes.ContainsKey(pair.Key) ? varTypes[pair.Key] : "obj";
                    sb.AppendLine(string.Format(" {0,-11} | {1,-7} | {2}", pair.Key, typeName, pair.Value));
                }
            }
            variableExplorerBox.Text = sb.ToString();
        }

        private void AddNewEditorTab(string title, string content, string? filePath = null)
        {
            if (codeTabControl.TabCount >= MAX_TABS) { Log("Limite maximale atteinte.", true); return; }
            TabPage tabPage = new TabPage(title) { Tag = filePath };
            TableLayoutPanel panel = new TableLayoutPanel() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55F));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            RichTextBox lineNumBox = new RichTextBox() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(40, 40, 40), ForeColor = Color.DarkGray, Font = new Font("Consolas", 11), ReadOnly = true, ScrollBars = RichTextBoxScrollBars.None, TabStop = false, BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.Yes };
            RichTextBox editor = new RichTextBox()
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 11),
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.None,
                WordWrap = false,
                Text = content,
                ReadOnly = false,
                Enabled = true,
                TabStop = true,
                HideSelection = false
            };

            Action updateLineNumbers = () => {
                int lineCount = editor.Lines.Length;
                if (lineCount < 1) lineCount = 1;
                var sb = new System.Text.StringBuilder();
                for (int i = 1; i <= lineCount; i++) sb.AppendLine(i.ToString());
                lineNumBox.Text = sb.ToString();
            };
            Action resetEditorViewport = () =>
            {
                editor.Select(0, 0);
                editor.ScrollToCaret();
                POINT editorOrigin = new POINT { X = 0, Y = 0 };
                SendMessage(editor.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref editorOrigin);
                POINT lineNumberOrigin = new POINT { X = 0, Y = 0 };
                SendMessage(lineNumBox.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref lineNumberOrigin);
            };
            editor.TextChanged += (s, e) => {
                updateLineNumbers();
                if (isHighlighting) return;
                isHighlighting = true;
                HighlightSyntax(editor);
                isHighlighting = false;
            };
            editor.HandleCreated += (s, e) =>
            {
                updateLineNumbers();
                editor.BeginInvoke(resetEditorViewport);
            };
            editor.VScroll += (s, e) => { POINT pt = new POINT(); SendMessage(editor.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pt); SendMessage(lineNumBox.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pt); };
            editor.MouseWheel += (s, e) => { POINT pt = new POINT(); SendMessage(editor.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pt); SendMessage(lineNumBox.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pt); };

            editor.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter)
                {
                    int selStart = editor.SelectionStart;
                    int lineIndex = editor.GetLineFromCharIndex(selStart);
                    string lineText = editor.Lines[lineIndex];
                    string indent = "";
                    foreach (char ch in lineText)
                    {
                        if (ch == ' ' || ch == '\t') indent += ch;
                        else break;
                    }
                    int lineStart = editor.GetFirstCharIndexFromLine(lineIndex);
                    int cursorOffset = selStart - lineStart;
                    string beforeCursor = cursorOffset > 0 ? lineText.Substring(0, cursorOffset) : "";
                    string afterCursor = cursorOffset < lineText.Length ? lineText.Substring(cursorOffset) : "";

                    if (beforeCursor.Trim().EndsWith("{"))
                    {
                        e.SuppressKeyPress = true;
                        editor.Select(lineStart, lineText.Length);

                        if (afterCursor.TrimStart().StartsWith("}"))
                        {
                            editor.SelectedText = beforeCursor + "\n" + indent + "    " + "\n" + indent + afterCursor;
                            editor.SelectionStart = lineStart + beforeCursor.Length + 1 + indent.Length + 4;
                        }
                        else
                        {
                            editor.SelectedText = beforeCursor + "\n" + indent + "    " + afterCursor + "\n" + indent + "}";
                            editor.SelectionStart = lineStart + beforeCursor.Length + 1 + indent.Length + 4;
                        }
                    }
                    else
                    {
                        e.SuppressKeyPress = true;
                        editor.Select(lineStart, lineText.Length);
                        editor.SelectedText = beforeCursor + "\n" + indent + afterCursor;
                        editor.SelectionStart = lineStart + beforeCursor.Length + 1 + indent.Length;
                    }
                }
            };

            editor.KeyPress += (s, e) => {
                char c = e.KeyChar;
                if ((c == ')' || c == ']' || c == '}' || c == '"') && editor.SelectionStart < editor.Text.Length && editor.Text[editor.SelectionStart] == c)
                {
                    editor.SelectionStart++;
                    e.Handled = true;
                    return;
                }
                char close = c == '(' ? ')' : c == '[' ? ']' : c == '{' ? '}' : c == '"' ? '"' : '\0';
                if (close != '\0') { int sStart = editor.SelectionStart; editor.SelectedText = $"{c}{close}"; editor.SelectionStart = sStart + 1; e.Handled = true; }
            };

            panel.Controls.Add(lineNumBox, 0, 0);
            panel.Controls.Add(editor, 1, 0);
            tabPage.Controls.Add(panel);
            codeTabControl.TabPages.Add(tabPage);
            codeTabControl.SelectedTab = tabPage;
            ApplyThemeTo(tabPage);
            UpdateWindowTitle();
            updateLineNumbers();
            HighlightSyntax(editor);
            ShowWorkspace();
            if (editor.IsHandleCreated) editor.BeginInvoke(resetEditorViewport);
        }
        private void HighlightSyntax(RichTextBox editor)
        {
            int sStart = editor.SelectionStart;
            int sLen = editor.SelectionLength;
            editor.SelectAll();
            editor.SelectionColor = currentTheme == "Clair" ? Color.FromArgb(35, 35, 35) : currentTheme == "Dracula" ? Color.FromArgb(248, 248, 242) : Color.White;
            HighlightRegex(editor, @"\b(str|int|dec|bool|change|break|write|read|loop|if|elif|else|func|return|Module|Start|Sol|Scr)\b", currentTheme == "Dracula" ? Color.FromArgb(189, 147, 249) : Color.FromArgb(86, 156, 214));
            HighlightRegex(editor, @"\b\d+(\.\d+)?\b", Color.FromArgb(181, 206, 168));
            HighlightRegex(editor, @"""[^""]*""", Color.FromArgb(206, 145, 120));
            editor.Select(sStart, sLen);
        }

        private static void HighlightRegex(RichTextBox editor, string pattern, Color color)
        {
            foreach (Match match in Regex.Matches(editor.Text, pattern))
            {
                editor.Select(match.Index, match.Length);
                editor.SelectionColor = color;
            }
        }

        private RichTextBox? GetCurrentEditor()
        {
            TableLayoutPanel? panel = codeTabControl.SelectedTab?.Controls.Count > 0
                ? codeTabControl.SelectedTab.Controls[0] as TableLayoutPanel
                : null;
            return panel?.Controls.Count > 1 ? panel.Controls[1] as RichTextBox : null;
        }

        private string? GetCurrentFilePath()
        {
            return codeTabControl.SelectedTab?.Tag as string;
        }

        private void BuildStartPage()
        {
            startPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 30, 30) };
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 3,
                BackColor = Color.FromArgb(30, 30, 30),
                Padding = new Padding(12)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));

            var title = new Label
            {
                Text = "Geode IDE",
                Dock = DockStyle.Fill,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 26, FontStyle.Bold),
                TextAlign = ContentAlignment.BottomCenter
            };
            layout.Controls.Add(title, 1, 0);

            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(0, 8, 0, 8),
                BackColor = Color.FromArgb(30, 30, 30)
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            openStartButton = CreateStartButton(string.Empty, OpenFile, 0);
            newStartButton = CreateStartButton(string.Empty, NewFile, 0);
            settingsStartButton = CreateStartButton(string.Empty, ShowSettings, 0);
            actions.Controls.Add(openStartButton, 0, 0);
            actions.Controls.Add(newStartButton, 1, 0);
            actions.Controls.Add(settingsStartButton, 2, 0);
            layout.Controls.Add(actions, 1, 1);
            ApplyLanguage();

            startPanel.Controls.Add(layout);
            Controls.Add(startPanel);
            startPanel.BringToFront();
        }

        private static Button CreateStartButton(string text, Action onClick, int width)
        {
            var button = new Button
            {
                Text = text,
                Width = width,
                Height = 42,
                Dock = DockStyle.Fill,
                Margin = new Padding(5),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(45, 45, 48),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10)
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 74);
            button.Click += (sender, args) => onClick();
            return button;
        }

        private void NewFile()
        {
            using var dialog = new Form
            {
                Text = GetText("newFileTitle"),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size(380, 250)
            };
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(18)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            for (int i = 0; i < 3; i++) layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33F));
            var prompt = new Label { Text = GetText("chooseType"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            layout.Controls.Add(prompt, 0, 0);

            string[] extensions = { ".ge", ".gem", ".kr" };
            string[] keys = { "solution", "module", "script" };
            for (int i = 0; i < extensions.Length; i++)
            {
                string extension = extensions[i];
                var button = new Button { Text = $"{GetText(keys[i])} ({extension})", Dock = DockStyle.Fill, Margin = new Padding(4) };
                button.Click += (sender, args) =>
                {
                    dialog.Tag = extension;
                    dialog.DialogResult = DialogResult.OK;
                };
                layout.Controls.Add(button, 0, i + 1);
            }
            dialog.Controls.Add(layout);
            ApplyThemeTo(dialog);

            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Tag is string selectedExtension)
                CreateNewFile(selectedExtension);
        }

        private void ShowSettings()
        {
            using var dialog = new Form
            {
                Text = GetText("settingsTitle"),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size(420, 230)
            };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 20));

            var languageLabel = new Label { Text = GetText("language"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            var languageChoice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            languageChoice.Items.AddRange(new object[] { "Français", "English" });
            languageChoice.SelectedItem = currentLanguage;
            var themeLabel = new Label { Text = GetText("theme"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            var themeChoice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            themeChoice.Items.AddRange(new object[] { GetText("light"), GetText("dark"), "Dracula" });
            themeChoice.SelectedItem = GetThemeLabel(currentTheme);
            layout.Controls.Add(languageLabel, 0, 0);
            layout.Controls.Add(languageChoice, 1, 0);
            layout.Controls.Add(themeLabel, 0, 1);
            layout.Controls.Add(themeChoice, 1, 1);

            var saveButton = new Button { Text = GetText("save"), Dock = DockStyle.Fill, DialogResult = DialogResult.OK };
            var cancelButton = new Button { Text = GetText("cancel"), Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
            layout.Controls.Add(saveButton, 0, 3);
            layout.Controls.Add(cancelButton, 1, 3);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = saveButton;
            dialog.CancelButton = cancelButton;
            ApplyThemeTo(dialog);

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            currentLanguage = Convert.ToString(languageChoice.SelectedItem) ?? "Français";
            string selectedTheme = Convert.ToString(themeChoice.SelectedItem) ?? GetText("dark");
            currentTheme = selectedTheme == "Dracula" ? "Dracula" : selectedTheme == "Light" || selectedTheme == "Clair" ? "Clair" : "Sombre";
            ApplyLanguage();
            ApplyThemeTo(this);
            SaveSettings();
        }

        private string GetThemeLabel(string theme)
        {
            return theme == "Dracula" ? "Dracula" : GetText(theme == "Clair" ? "light" : "dark");
        }

        private string GetText(string key)
        {
            bool english = currentLanguage == "English";
            return key switch
            {
                "file" => english ? "File" : "Fichier",
                "new" => english ? "New..." : "Nouveau...",
                "open" => english ? "Open..." : "Ouvrir...",
                "save" => english ? "Save" : "Enregistrer",
                "settings" => english ? "Settings" : "Paramètres",
                "run" => english ? "Run" : "Exécuter",
                "debug" => english ? "Debug" : "Déboguer",
                "openHome" => english ? "Open" : "Ouvrir",
                "newHome" => english ? "New" : "Nouveau",
                "newFileTitle" => english ? "New Geode file" : "Nouveau fichier Geode",
                "chooseType" => english ? "Choose a file type:" : "Choisissez le type de fichier :",
                "solution" => english ? "Solution" : "Solution",
                "module" => english ? "Module" : "Module",
                "script" => english ? "Script" : "Script",
                "settingsTitle" => english ? "Geode IDE Settings" : "Paramètres de Geode IDE",
                "language" => english ? "Language" : "Langue",
                "theme" => english ? "Theme" : "Thème",
                "light" => english ? "Light" : "Clair",
                "dark" => english ? "Dark" : "Sombre",
                "cancel" => english ? "Cancel" : "Annuler",
                _ => key
            };
        }

        private void ApplyLanguage()
        {
            if (openStartButton != null) openStartButton.Text = GetText("openHome");
            if (newStartButton != null) newStartButton.Text = GetText("newHome");
            if (settingsStartButton != null) settingsStartButton.Text = GetText("settings");
            if (editorToolStrip != null)
            {
                if (editorToolStrip.Items.Count > 0) editorToolStrip.Items[0].Text = "▶ " + GetText("run");
                if (debugToolStripButton != null) debugToolStripButton.Text = "🐞 " + GetText("debug");
                if (editorToolStrip.Items.Count > 4) editorToolStrip.Items[4].Text = "📂 " + GetText("openHome");
                if (editorToolStrip.Items.Count > 5) editorToolStrip.Items[5].Text = "💾 " + GetText("save");
            }
            ApplyToolStripTheme();
        }

        private void ApplyToolStripTheme()
        {
            if (editorToolStrip == null) return;
            Color surface = currentTheme == "Clair" ? Color.White : currentTheme == "Dracula" ? Color.FromArgb(50, 52, 66) : Color.FromArgb(45, 45, 48);
            Color foreground = currentTheme == "Clair" ? Color.FromArgb(35, 35, 35) : currentTheme == "Dracula" ? Color.FromArgb(248, 248, 242) : Color.White;
            foreach (ToolStripItem item in editorToolStrip.Items)
            {
                item.BackColor = surface;
                item.ForeColor = foreground;
            }
        }

        private string GetSettingsPath()
        {
            return System.IO.Path.Combine(Application.UserAppDataPath, "settings.json");
        }

        private void LoadSettings()
        {
            string path = GetSettingsPath();
            if (!System.IO.File.Exists(path)) return;
            try
            {
                GeodeSettings? settings = JsonSerializer.Deserialize<GeodeSettings>(System.IO.File.ReadAllText(path));
                if (settings == null) throw new FormatException("Le fichier de paramètres Geode est vide ou invalide.");
                if (settings.Language is "Français" or "English") currentLanguage = settings.Language;
                if (settings.Theme is "Clair" or "Sombre" or "Dracula") currentTheme = settings.Theme;
            }
            catch (System.IO.IOException ex)
            {
                MessageBox.Show($"Impossible de lire les paramètres : {ex.Message}", "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show($"Accès aux paramètres refusé : {ex.Message}", "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (JsonException ex)
            {
                MessageBox.Show($"Le fichier de paramètres est invalide : {ex.Message}", "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (FormatException ex)
            {
                MessageBox.Show(ex.Message, "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SaveSettings()
        {
            try
            {
                System.IO.Directory.CreateDirectory(Application.UserAppDataPath);
                string json = JsonSerializer.Serialize(new GeodeSettings { Language = currentLanguage, Theme = currentTheme });
                System.IO.File.WriteAllText(GetSettingsPath(), json);
            }
            catch (System.IO.IOException ex)
            {
                MessageBox.Show($"Impossible d’enregistrer les paramètres : {ex.Message}", "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show($"Accès aux paramètres refusé : {ex.Message}", "Geode IDE", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ApplyThemeTo(Control root)
        {
            Color background;
            Color surface;
            Color foreground;
            Color accent;
            if (currentTheme == "Clair")
            {
                background = Color.FromArgb(245, 245, 245);
                surface = Color.White;
                foreground = Color.FromArgb(35, 35, 35);
                accent = Color.FromArgb(0, 120, 215);
            }
            else if (currentTheme == "Dracula")
            {
                background = Color.FromArgb(40, 42, 54);
                surface = Color.FromArgb(50, 52, 66);
                foreground = Color.FromArgb(248, 248, 242);
                accent = Color.FromArgb(189, 147, 249);
            }
            else
            {
                background = Color.FromArgb(30, 30, 30);
                surface = Color.FromArgb(45, 45, 48);
                foreground = Color.White;
                accent = Color.FromArgb(0, 122, 204);
            }

            root.BackColor = background;
            root.ForeColor = foreground;
            foreach (Control control in root.Controls)
            {
                if (control is RichTextBox richTextBox)
                {
                    richTextBox.BackColor = control == variableExplorerBox && currentTheme == "Clair" ? Color.White : surface;
                    richTextBox.ForeColor = control == variableExplorerBox && currentTheme == "Clair" ? Color.FromArgb(35, 35, 35) : foreground;
                }
                else if (control is Button button)
                {
                    button.BackColor = surface;
                    button.ForeColor = foreground;
                    button.FlatAppearance.BorderColor = accent;
                }
                else if (control is DataGridView grid)
                {
                    grid.BackgroundColor = background;
                    grid.GridColor = accent;
                    grid.ColumnHeadersDefaultCellStyle.BackColor = surface;
                    grid.ColumnHeadersDefaultCellStyle.ForeColor = foreground;
                    grid.DefaultCellStyle.BackColor = surface;
                    grid.DefaultCellStyle.ForeColor = foreground;
                    grid.DefaultCellStyle.SelectionBackColor = accent;
                    grid.DefaultCellStyle.SelectionForeColor = foreground;
                }
                else
                {
                    control.BackColor = control is Label ? background : surface;
                    control.ForeColor = foreground;
                }
                ApplyThemeTo(control);
            }

            if (root == this)
            {
                if (editorToolStrip != null)
                {
                    editorToolStrip.BackColor = surface;
                    editorToolStrip.ForeColor = foreground;
                }
                ApplyToolStripTheme();
                codeTabControl.Invalidate();
                foreach (TabPage page in codeTabControl.TabPages)
                {
                    if (page.Controls.Count > 0 && page.Controls[0] is TableLayoutPanel panel && panel.Controls.Count > 1 && panel.Controls[1] is RichTextBox editor)
                    {
                        editor.BackColor = surface;
                        editor.ForeColor = foreground;
                        HighlightSyntax(editor);
                    }
                }
            }
        }

        private void ShowStandardLibrary()
        {
            string executablePath = System.IO.Path.Combine(AppContext.BaseDirectory, "GeodeStandardLibrary.exe");
            if (!System.IO.File.Exists(executablePath))
            {
                MessageBox.Show(this, "L’application console Geode Standard Library est introuvable.", "Geode Standard Library", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = executablePath,
                    WorkingDirectory = AppContext.BaseDirectory,
                    UseShellExecute = true
                });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(this, $"Impossible de démarrer Geode Standard Library : {ex.Message}", "Geode Standard Library", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CreateNewFile(string extension)
        {
            int fileNumber = codeTabControl.TabCount + 1;
            string title = extension switch
            {
                ".ge" => $"solution_{fileNumber}.ge",
                ".gem" => $"module_{fileNumber}.gem",
                ".kr" => $"script_{fileNumber}.kr",
                _ => throw new ArgumentOutOfRangeException(nameof(extension), "Extension de fichier Geode non prise en charge.")
            };
            AddNewEditorTab(title, string.Empty);
        }

        private void UpdateWindowTitle()
        {
            TabPage? selectedTab = codeTabControl?.SelectedTab;
            Text = selectedTab == null
                ? "Geode IDE"
                : $"Geode IDE - {selectedTab.Text}";
        }

        private void ShowStartPage()
        {
            if (workspaceSplitter != null) workspaceSplitter.Visible = false;
            if (editorToolStrip != null) editorToolStrip.Visible = false;
            if (startPanel != null)
            {
                startPanel.Visible = true;
                startPanel.BringToFront();
            }
            UpdateWindowTitle();
        }

        private void OpenFilePath(string filePath)
        {
            if (!System.IO.File.Exists(filePath))
                throw new System.IO.FileNotFoundException("Le fichier Geode est introuvable.", filePath);

            string extension = System.IO.Path.GetExtension(filePath);
            if (!new[] { ".ge", ".gem", ".kr" }.Contains(extension, StringComparer.OrdinalIgnoreCase))
                throw new FormatException("Ce fichier n’est pas pris en charge par Geode IDE.");

            string title = System.IO.Path.GetFileName(filePath);
            string content = System.IO.File.ReadAllText(filePath);
            AddNewEditorTab(title, content, filePath);
        }

        private void EnsureFileAssociations()
        {
            string executablePath = Application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(executablePath)) return;

            string command = "\"" + executablePath + "\" \"%1\"";
            string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "GeodeLogo.ico");
            string iconLocation = "\"" + iconPath + "\"";
            foreach (string extension in new[] { ".ge", ".gem", ".kr" })
            {
                string progId = "GeodeIDE." + extension.TrimStart('.').ToUpperInvariant();
                try
                {
                    using (RegistryKey? extensionKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{extension}"))
                    {
                        extensionKey?.SetValue(string.Empty, progId);
                    }
                    using (RegistryKey? progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
                    {
                        progKey?.SetValue(string.Empty, extension switch
                        {
                            ".ge" => "Solution Geode",
                            ".gem" => "Module Geode",
                            _ => "Script Geode"
                        });
                    }
                    using (RegistryKey? iconKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\DefaultIcon"))
                    {
                        iconKey?.SetValue(string.Empty, iconLocation);
                    }
                    using (RegistryKey? commandKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\shell\open\command"))
                    {
                        commandKey?.SetValue(string.Empty, command);
                    }
                }
                catch (System.Security.SecurityException ex)
                {
                    Log($"Association {extension} non enregistrée : {ex.Message}", true);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Log($"Association {extension} refusée : {ex.Message}", true);
                }
                catch (System.IO.IOException ex)
                {
                    Log($"Association {extension} impossible : {ex.Message}", true);
                }
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        private void ShowWorkspace()
        {
            if (startPanel != null) startPanel.Visible = false;
            if (workspaceSplitter != null)
            {
                workspaceSplitter.Visible = true;
                workspaceSplitter.BringToFront();
            }
            if (editorToolStrip != null)
            {
                editorToolStrip.Visible = true;
                editorToolStrip.BringToFront();
            }
        }

        private void OpenFile()
        {
            using OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Fichiers Geode (*.ge;*.gem;*.kr)|*.ge;*.gem;*.kr|Tous les fichiers (*.*)|*.*",
                Title = "Ouvrir un fichier Geode"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                OpenFilePath(dialog.FileName);
            }
            catch (System.IO.IOException ex)
            {
                Log($"Impossible d’ouvrir le fichier : {ex.Message}", true);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log($"Accès refusé : {ex.Message}", true);
            }
        }

        private void SaveFile()
        {
            RichTextBox? editor = GetCurrentEditor();
            if (editor == null || codeTabControl.SelectedTab == null) return;

            string currentExtension = System.IO.Path.GetExtension(codeTabControl.SelectedTab.Text);
            using SaveFileDialog dialog = new SaveFileDialog
            {
                Filter = "Solution Geode (*.ge)|*.ge|Module Geode (*.gem)|*.gem|Script Geode (*.kr)|*.kr|Tous les fichiers (*.*)|*.*",
                FilterIndex = currentExtension.Equals(".gem", StringComparison.OrdinalIgnoreCase) ? 2
                    : currentExtension.Equals(".kr", StringComparison.OrdinalIgnoreCase) ? 3 : 1,
                DefaultExt = currentExtension.TrimStart('.'),
                AddExtension = true,
                FileName = codeTabControl.SelectedTab.Text,
                Title = "Enregistrer le fichier Geode"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                System.IO.File.WriteAllText(dialog.FileName, editor.Text);
                codeTabControl.SelectedTab.Text = System.IO.Path.GetFileName(dialog.FileName);
                codeTabControl.SelectedTab.Tag = dialog.FileName;
                UpdateWindowTitle();
                Log("Fichier enregistré.");
            }
            catch (System.IO.IOException ex)
            {
                Log($"Impossible d’enregistrer le fichier : {ex.Message}", true);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log($"Accès refusé : {ex.Message}", true);
            }
        }

        private sealed class GeodeLine
        {
            public string Text { get; }
            public int Number { get; }

            public GeodeLine(string text, int number)
            {
                Text = text;
                Number = number;
            }
        }

        private sealed class GeodeFunction
        {
            public List<string> Parameters { get; }
            public List<GeodeLine> Body { get; }

            public GeodeFunction(List<string> parameters, List<GeodeLine> body)
            {
                Parameters = parameters;
                Body = body;
            }
        }

        private sealed class ExecutionScope
        {
            public Dictionary<string, object> Variables { get; } = new Dictionary<string, object>(StringComparer.Ordinal);
            public Dictionary<string, string> Types { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public ExecutionScope? Parent { get; }
            public bool HasReturned { get; set; }
            public object? ReturnValue { get; set; }

            public ExecutionScope(ExecutionScope? parent = null)
            {
                Parent = parent;
            }
        }

        private void RunCode()
        {
            RichTextBox? editor = GetCurrentEditor();
            if (editor == null) return;

            consoleBox.Clear();
            Log(GeodeLibrary.GetWelcomeMessage());
            string? sourcePath = GetCurrentFilePath();
            string extension = System.IO.Path.GetExtension(sourcePath ?? codeTabControl.SelectedTab?.Text ?? string.Empty);
            if (string.Equals(extension, ".gem", StringComparison.OrdinalIgnoreCase))
            {
                Log("Un module .gem fournit des fonctions et ne peut pas être exécuté directement.", true);
                return;
            }
            if (string.Equals(extension, ".kr", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    Log("Enregistrez le fichier .kr avant de le lancer dans le navigateur.", true);
                    return;
                }
                try
                {
                    StartWebsite(sourcePath, editor.Text);
                }
                catch (OperationCanceledException)
                {
                    Log("Exécution annulée pendant la saisie.");
                }
                catch (FormatException ex)
                {
                    Log(ex.Message, true);
                }
                return;
            }

            var globalScope = new ExecutionScope();
            var functions = new Dictionary<string, GeodeFunction>(StringComparer.Ordinal);
            List<GeodeLine> lines = ParseSourceLines(editor.Text);
            int index = 0;

            try
            {
                ExecuteLines(lines, ref index, globalScope, functions, 0, sourcePath);
            }
            catch (OperationCanceledException)
            {
                Log("Exécution annulée pendant la saisie.");
            }
            catch (FormatException ex)
            {
                Log(ex.Message, true);
            }

            UpdateVariableExplorer(globalScope.Variables, globalScope.Types);
        }

        private static List<GeodeLine> ParseSourceLines(string source)
        {
            var result = new List<GeodeLine>();
            string[] sourceLines = source.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int lineNumber = 0; lineNumber < sourceLines.Length; lineNumber++)
            {
                string line = sourceLines[lineNumber];
                var statement = new System.Text.StringBuilder();
                bool inString = false;
                bool escaped = false;

                void FlushStatement()
                {
                    string text = statement.ToString().Trim();
                    if (text.Length > 0) result.Add(new GeodeLine(text, lineNumber + 1));
                    statement.Clear();
                }

                for (int i = 0; i < line.Length; i++)
                {
                    char current = line[i];
                    if (!inString && (current == '#' || (current == '/' && i + 1 < line.Length && line[i + 1] == '/'))) break;

                    if (current == '"' && !escaped) inString = !inString;
                    if (!inString && (current == '{' || current == '}' || current == ';'))
                    {
                        FlushStatement();
                        if (current != ';') result.Add(new GeodeLine(current.ToString(), lineNumber + 1));
                        escaped = false;
                        continue;
                    }

                    statement.Append(current);
                    if (current == '\\' && !escaped) escaped = true;
                    else escaped = false;
                }

                FlushStatement();
            }
            return result;
        }

        private static string ResolveRelatedFile(string fileName, string? sourcePath)
        {
            string baseDirectory = sourcePath == null
                ? Environment.CurrentDirectory
                : System.IO.Path.GetDirectoryName(sourcePath) ?? Environment.CurrentDirectory;
            string candidate = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDirectory, fileName));
            if (System.IO.File.Exists(candidate)) return candidate;
            throw new FormatException($"Fichier '{fileName}' introuvable dans '{baseDirectory}'.");
        }

        private static void LoadModuleFunctions(string modulePath, string moduleName, Dictionary<string, GeodeFunction> functions)
        {
            if (functions.Keys.Any(name => name.StartsWith(moduleName + ".", StringComparison.Ordinal))) return;

            string source;
            try
            {
                source = System.IO.File.ReadAllText(modulePath);
            }
            catch (System.IO.IOException ex)
            {
                throw new FormatException($"Impossible de lire le module '{modulePath}' : {ex.Message}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new FormatException($"Accès refusé au module '{modulePath}' : {ex.Message}", ex);
            }

            List<GeodeLine> lines = ParseSourceLines(source);
            int index = 0;
            while (index < lines.Count)
            {
                GeodeLine line = lines[index++];
                Match function = Regex.Match(line.Text, @"^func\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)$");
                if (!function.Success)
                    throw new FormatException($"Module '{moduleName}', ligne {line.Number} : seules les déclarations func sont autorisées.");

                List<string> parameters = SplitArguments(function.Groups[2].Value);
                foreach (string parameter in parameters)
                {
                    if (!Regex.IsMatch(parameter, @"^[a-zA-Z_][a-zA-Z0-9_]*$"))
                        throw new FormatException($"Module '{moduleName}', ligne {line.Number} : paramètre '{parameter}' invalide.");
                }

                string qualifiedName = moduleName + "." + function.Groups[1].Value;
                if (functions.ContainsKey(qualifiedName))
                    throw new FormatException($"La fonction '{qualifiedName}' est déjà définie.");
                functions.Add(qualifiedName, new GeodeFunction(parameters, ConsumeBlock(lines, ref index, line.Number)));
            }
        }

        private string RenderKrScript(string source, string title, string sourcePath)
        {
            var output = new System.Text.StringBuilder();
            var scope = new ExecutionScope();
            var functions = new Dictionary<string, GeodeFunction>(StringComparer.Ordinal);
            List<GeodeLine> lines = ParseSourceLines(source);
            int index = 0;
            System.Text.StringBuilder? previousOutput = activeScriptOutput;
            activeScriptOutput = output;
            try
            {
                ExecuteLines(lines, ref index, scope, functions, 0, sourcePath);
            }
            finally
            {
                activeScriptOutput = previousOutput;
            }

            UpdateVariableExplorer(scope.Variables, scope.Types);
            return "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>" +
                System.Net.WebUtility.HtmlEncode(title) + "</title><style>body{margin:0;padding:24px;background:#202020;color:#f5f5f5;font:16px Consolas,monospace}" +
                "pre{white-space:pre-wrap;overflow-wrap:anywhere}</style></head><body><pre>" +
                System.Net.WebUtility.HtmlEncode(output.ToString()) + "</pre></body></html>";
        }

        private void AppendExecutionOutput(string text)
        {
            if (activeScriptOutput != null)
                activeScriptOutput.AppendLine(text);
            else
                consoleBox.AppendText(text + Environment.NewLine);
        }

        private void RenderKrLines(List<GeodeLine> lines, ref int index, ExecutionScope scope, Dictionary<string, GeodeFunction> functions, System.Text.StringBuilder body, ref string title, ref string background, ref string foreground, ref string accent, int depth)
        {
            while (index < lines.Count)
            {
                GeodeLine line = lines[index++];
                string sourceLine = line.Text.Trim();
                if (sourceLine.Length == 0) continue;

                try
                {
                    Match function = Regex.Match(sourceLine, @"^func\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)$");
                    if (function.Success)
                    {
                        List<string> parameters = SplitArguments(function.Groups[2].Value);
                        functions[function.Groups[1].Value] = new GeodeFunction(parameters, ConsumeBlock(lines, ref index, line.Number));
                        continue;
                    }

                    Match loop = Regex.Match(sourceLine, @"^loop\s*\((.*)\)$");
                    if (loop.Success)
                    {
                        List<GeodeLine> loopBody = ConsumeBlock(lines, ref index, line.Number);
                        int iterations = 0;
                        while (EvaluateCondition(loop.Groups[1].Value, scope, functions, null, depth))
                        {
                            if (++iterations > 100000) throw new FormatException("La boucle a dépassé 100 000 répétitions.");
                            int loopIndex = 0;
                            RenderKrLines(loopBody, ref loopIndex, scope, functions, body, ref title, ref background, ref foreground, ref accent, depth + 1);
                        }
                        continue;
                    }

                    Match conditional = Regex.Match(sourceLine, @"^if\s*\((.*)\)$");
                    if (conditional.Success)
                    {
                        bool branchTaken = false;
                        List<GeodeLine> branchBody = ConsumeBlock(lines, ref index, line.Number);
                        if (EvaluateCondition(conditional.Groups[1].Value, scope, functions, null, depth))
                        {
                            int branchIndex = 0;
                            RenderKrLines(branchBody, ref branchIndex, scope, functions, body, ref title, ref background, ref foreground, ref accent, depth + 1);
                            branchTaken = true;
                        }
                        while (index < lines.Count)
                        {
                            Match elif = Regex.Match(lines[index].Text, @"^elif\s*\((.*)\)$");
                            bool isElse = lines[index].Text.Trim() == "else";
                            if (!elif.Success && !isElse) break;
                            GeodeLine branchLine = lines[index++];
                            branchBody = ConsumeBlock(lines, ref index, branchLine.Number);
                            if (!branchTaken && (isElse || EvaluateCondition(elif.Groups[1].Value, scope, functions, null, depth)))
                            {
                                int branchIndex = 0;
                                RenderKrLines(branchBody, ref branchIndex, scope, functions, body, ref title, ref background, ref foreground, ref accent, depth + 1);
                                branchTaken = true;
                            }
                        }
                        continue;
                    }

                    Match declaration = Regex.Match(sourceLine, @"^(str|int|dec|bool)\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                    if (declaration.Success)
                    {
                        string type = declaration.Groups[1].Value;
                        string name = declaration.Groups[2].Value;
                        object declaredValue = ConvertToType(EvaluateValue(declaration.Groups[3].Value, scope, functions, null, depth), type);
                        scope.Variables[name] = declaredValue;
                        scope.Types[name] = type;
                        continue;
                    }

                    Match assignment = Regex.Match(sourceLine, @"^([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                    if (assignment.Success)
                    {
                        ExecutionScope? owner = FindScope(scope, assignment.Groups[1].Value);
                        if (owner == null) throw new FormatException($"Variable '{assignment.Groups[1].Value}' non déclarée.");
                        owner.Variables[assignment.Groups[1].Value] = ConvertToType(EvaluateValue(assignment.Groups[2].Value, scope, functions, null, depth), owner.Types[assignment.Groups[1].Value]);
                        continue;
                    }

                    Match directive = Regex.Match(sourceLine, @"^([a-zA-Z_][a-zA-Z0-9_]*)\s*(.*)$");
                    if (!directive.Success) continue;
                    string command = directive.Groups[1].Value.ToLowerInvariant();
                    string value = directive.Groups[2].Value.Trim();

                    if (command == "theme")
                    {
                        string theme = value.Trim().Trim('"');
                        if (!new[] { "dark", "light", "dracula" }.Contains(theme, StringComparer.OrdinalIgnoreCase))
                            theme = ResolveKrText(value, scope, functions, depth).Trim('"');

                        switch (theme.ToLowerInvariant())
                        {
                            case "dark":
                                background = "#202020";
                                foreground = "#ffffff";
                                accent = "#007acc";
                                break;
                            case "light":
                                background = "#f5f5f5";
                                foreground = "#202020";
                                accent = "#0078d7";
                                break;
                            case "dracula":
                                background = "#282a36";
                                foreground = "#f8f8f2";
                                accent = "#bd93f9";
                                break;
                            default:
                                throw new FormatException($"Thème '{theme}' inconnu. Thèmes disponibles : dark, light, dracula.");
                        }
                        continue;
                    }

                    KrLayout layout = ParseKrLayout(ref value);
                    string style = $"left:{layout.X.ToString(System.Globalization.CultureInfo.InvariantCulture)}px;top:{layout.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}px;width:{layout.Width.ToString(System.Globalization.CultureInfo.InvariantCulture)}px;height:{layout.Height.ToString(System.Globalization.CultureInfo.InvariantCulture)}px";

                    if (command == "link")
                    {
                        List<string> linkParts = SplitArguments(value);
                        if (linkParts.Count == 2)
                        {
                            string linkText = ResolveKrText(linkParts[0].Trim(), scope, functions, depth).Trim('"');
                            string linkUrl = ResolveKrText(linkParts[1].Trim(), scope, functions, depth).Trim('"');
                            body.AppendLine($"<a class=\"geode-element\" style=\"{style}\" href=\"{System.Net.WebUtility.HtmlEncode(linkUrl)}\">{System.Net.WebUtility.HtmlEncode(linkText)}</a>");
                        }
                        else
                        {
                            throw new FormatException("link attend le texte et l’URL, par exemple link \"Documentation\", \"https://example.com\".");
                        }
                        continue;
                    }

                    string text = ResolveKrText(value, scope, functions, depth).Trim('"');
                    switch (command)
                    {
                        case "title": title = text; break;
                        case "heading": body.AppendLine($"<h1 class=\"geode-element\" style=\"{style}\">{System.Net.WebUtility.HtmlEncode(text)}</h1>"); break;
                        case "subheading": body.AppendLine($"<h2 class=\"geode-element\" style=\"{style}\">{System.Net.WebUtility.HtmlEncode(text)}</h2>"); break;
                        case "text":
                        case "paragraph": body.AppendLine($"<p class=\"geode-element\" style=\"{style}\">{System.Net.WebUtility.HtmlEncode(text)}</p>"); break;
                        case "button": body.AppendLine($"<button class=\"geode-element\" style=\"{style}\">{System.Net.WebUtility.HtmlEncode(text)}</button>"); break;
                        case "write":
                        case "read": body.AppendLine($"<p class=\"geode-element\" style=\"{style}\">{System.Net.WebUtility.HtmlEncode(text)}</p>"); break;
                        case "link":
                            var linkParts = SplitArguments(text);
                            if (linkParts.Count >= 2) body.AppendLine($"<a class=\"geode-element\" style=\"{style}\" href=\"{System.Net.WebUtility.HtmlEncode(linkParts[1].Trim('\"'))}\">{System.Net.WebUtility.HtmlEncode(linkParts[0].Trim('\"'))}</a>");
                            break;
                        case "image": body.AppendLine($"<img class=\"geode-element\" style=\"{style}\" src=\"{System.Net.WebUtility.HtmlEncode(text)}\" alt=\"Geode image\" />"); break;
                    }
                }
                catch (FormatException ex)
                {
                    throw new FormatException($"Ligne {line.Number}: {ex.Message}", ex);
                }
            }
        }

        private string ResolveKrText(string value, ExecutionScope scope, Dictionary<string, GeodeFunction> functions, int depth)
        {
            value = value.Trim();
            if (value.Length == 0) return string.Empty;
            object result = EvaluateValue(value, scope, functions, null, depth);
            return Convert.ToString(result, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static KrLayout ParseKrLayout(ref string value)
        {
            var layout = new KrLayout { X = 20, Y = 20, Width = 360, Height = 60 };

            Match named = Regex.Match(value, @"(?:^|\s)x\s*=\s*(-?\d+(?:\.\d+)?)\s*y\s*=\s*(-?\d+(?:\.\d+)?)\s*(?:L|l)\s*=\s*(-?\d+(?:\.\d+)?)\s*(?:l|L)\s*=\s*(-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (named.Success)
            {
                layout.X = decimal.ToDouble(decimal.Parse(named.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Y = decimal.ToDouble(decimal.Parse(named.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Width = decimal.ToDouble(decimal.Parse(named.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Height = decimal.ToDouble(decimal.Parse(named.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture));
                value = value.Remove(named.Index, named.Length).Trim();
                return layout;
            }

            Match compact = Regex.Match(value, @"(?:^|\s)(-?\d+(?:\.\d+)?)\s*;\s*(-?\d+(?:\.\d+)?)\s+(?:size\s+)?(-?\d+(?:\.\d+)?)\s*;\s*(-?\d+(?:\.\d+)?)\s*$", RegexOptions.IgnoreCase);
            if (compact.Success)
            {
                layout.X = decimal.ToDouble(decimal.Parse(compact.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Y = decimal.ToDouble(decimal.Parse(compact.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Width = decimal.ToDouble(decimal.Parse(compact.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));
                layout.Height = decimal.ToDouble(decimal.Parse(compact.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture));
                value = value.Remove(compact.Index, compact.Length).Trim();
            }
            return layout;
        }

        private sealed class KrLayout
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
        }

        private void CompileActiveSolution(string? sourcePathOverride = null, string? sourceOverride = null, bool chooseOutputLocation = false)
        {
            RichTextBox? editor = GetCurrentEditor();
            string? sourcePath = sourcePathOverride ?? GetCurrentFilePath();
            string source = sourceOverride ?? editor?.Text ?? string.Empty;

            if (editor == null) throw new FormatException("Aucun éditeur actif à compiler.");
            source = editor.Text;
            if (string.Equals(System.IO.Path.GetExtension(sourcePath ?? codeTabControl.SelectedTab?.Text ?? string.Empty), ".gem", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Un module .gem ne peut pas être compilé seul. Utilisez une solution .ge.");
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                SaveFile();
                sourcePath = GetCurrentFilePath();
            }
            if (string.IsNullOrWhiteSpace(sourcePath))
                throw new FormatException("Enregistrez le fichier Geode avant de le compiler.");
            System.IO.File.WriteAllText(sourcePath, source);

            string solutionName = SanitizeFileName(System.IO.Path.GetFileNameWithoutExtension(sourcePath));
            string sourceDirectory = System.IO.Path.GetDirectoryName(sourcePath) ?? Environment.CurrentDirectory;
            string defaultOutputDirectory = System.IO.Path.Combine(sourceDirectory, "Build", solutionName, "Output");
            string outputDirectory = defaultOutputDirectory;
            bool includeSolution = false;
            if (chooseOutputLocation && !TryChooseCompileOutputDirectory(defaultOutputDirectory, sourceDirectory, out outputDirectory, out includeSolution))
                return;

            string buildDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GeodeIDE", "Build", solutionName + "_" + Guid.NewGuid().ToString("N"));
            string publishedDirectory = System.IO.Path.Combine(buildDirectory, "bin", "Release", "net11.0-windows", "win-x64", "publish");
            try
            {
                System.IO.Directory.CreateDirectory(buildDirectory);

                string projectFile = System.IO.Path.Combine(buildDirectory, solutionName + ".csproj");
                string programFile = System.IO.Path.Combine(buildDirectory, "Program.cs");
                System.IO.File.WriteAllText(System.IO.Path.Combine(buildDirectory, System.IO.Path.GetFileName(sourcePath)), source);

                string csproj = $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0-windows</TargetFramework>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <SelfContained>true</SelfContained>
    <PublishSingleFile>true</PublishSingleFile>
    <IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
</Project>";
                System.IO.File.WriteAllText(projectFile, csproj);
                System.IO.File.WriteAllText(programFile, GenerateExecutableSource(source));

                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "dotnet",
                        Arguments = $"publish \"{projectFile}\" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        WorkingDirectory = buildDirectory
                    }
                };

                Log($"Compilation de '{solutionName}'...");
                try
                {
                    process.Start();
                }
                catch (Win32Exception ex)
                {
                    throw new FormatException($"dotnet n’a pas pu démarrer : {ex.Message}", ex);
                }
                string standardOutput = process.StandardOutput.ReadToEnd();
                string standardError = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode != 0)
                    throw new FormatException($"Échec de la compilation.{Environment.NewLine}{standardError}{Environment.NewLine}{standardOutput}");

                string publishedExecutablePath = System.IO.Path.Combine(publishedDirectory, solutionName + ".exe");
                if (!System.IO.File.Exists(publishedExecutablePath))
                    throw new FormatException($"Compilation terminée sans créer l’exécutable attendu : {publishedExecutablePath}");

                System.IO.Directory.CreateDirectory(outputDirectory);
                string executablePath = System.IO.Path.Combine(outputDirectory, solutionName + ".exe");
                System.IO.File.Copy(publishedExecutablePath, executablePath, overwrite: true);
                CopyRequiredModules(source, sourcePath, outputDirectory);

                if (includeSolution)
                {
                    string solutionCopyPath = System.IO.Path.Combine(outputDirectory, System.IO.Path.GetFileName(sourcePath));
                    if (!string.Equals(System.IO.Path.GetFullPath(sourcePath), System.IO.Path.GetFullPath(solutionCopyPath), StringComparison.OrdinalIgnoreCase))
                        System.IO.File.Copy(sourcePath, solutionCopyPath, overwrite: true);
                }

                Log($"Compilation réussie : {executablePath}");
                Log($"L’exécutable se trouve dans : {outputDirectory}");
                if (includeSolution)
                    Log($"Le fichier source Geode a également été copié dans : {outputDirectory}");
            }
            finally
            {
                if (System.IO.Directory.Exists(buildDirectory))
                {
                    try
                    {
                        System.IO.Directory.Delete(buildDirectory, recursive: true);
                    }
                    catch (System.IO.IOException ex)
                    {
                        Log($"Les fichiers temporaires de compilation n’ont pas pu être supprimés : {ex.Message}", true);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        Log($"Les fichiers temporaires de compilation n’ont pas pu être supprimés : {ex.Message}", true);
                    }
                }
            }
        }

        private static void CopyRequiredModules(string solutionSource, string solutionPath, string outputDirectory)
        {
            var pendingSources = new Stack<(string Source, string Path)>();
            var copiedModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            pendingSources.Push((solutionSource, solutionPath));

            while (pendingSources.Count > 0)
            {
                (string currentSource, string currentPath) = pendingSources.Pop();
                foreach (GeodeLine line in ParseSourceLines(currentSource))
                {
                    Match moduleImport = Regex.Match(line.Text.Trim(), @"^Module\.([a-zA-Z_][a-zA-Z0-9_]*)\.gem$", RegexOptions.IgnoreCase);
                    if (!moduleImport.Success)
                        continue;

                    string moduleName = moduleImport.Groups[1].Value;
                    string modulePath = ResolveRelatedFile(moduleName + ".gem", currentPath);
                    if (!copiedModules.Add(System.IO.Path.GetFullPath(modulePath)))
                        continue;

                    string moduleSource = System.IO.File.ReadAllText(modulePath);
                    string destinationPath = System.IO.Path.Combine(outputDirectory, System.IO.Path.GetFileName(modulePath));
                    if (!string.Equals(System.IO.Path.GetFullPath(modulePath), System.IO.Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
                        System.IO.File.Copy(modulePath, destinationPath, overwrite: true);
                    pendingSources.Push((moduleSource, modulePath));
                }
            }
        }

        private bool TryChooseCompileOutputDirectory(string defaultOutputDirectory, string initialDirectory, out string outputDirectory, out bool includeSolution)
        {
            using Form dialog = new Form
            {
                Text = "Options de compilation",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size(620, 160)
            };

            Label folderLabel = new Label { Text = "Dossier de destination de l’exécutable :", AutoSize = true, Location = new Point(12, 14) };
            TextBox folderTextBox = new TextBox { Text = defaultOutputDirectory, Location = new Point(15, 38), Width = 490, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Button browseButton = new Button { Text = "Parcourir...", Location = new Point(514, 36), Width = 94, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            CheckBox includeSolutionCheckBox = new CheckBox
            {
                Text = "Copier aussi le fichier Geode source dans ce dossier",
                AutoSize = true,
                Location = new Point(15, 73)
            };
            Button cancelButton = new Button { Text = "Annuler", DialogResult = DialogResult.Cancel, Location = new Point(423, 116), Width = 88 };
            Button compileButton = new Button { Text = "Compiler", DialogResult = DialogResult.OK, Location = new Point(520, 116), Width = 88 };

            browseButton.Click += (sender, args) =>
            {
                using FolderBrowserDialog folderDialog = new FolderBrowserDialog
                {
                    Description = "Choisissez le dossier où placer l’exécutable.",
                    SelectedPath = System.IO.Directory.Exists(folderTextBox.Text) ? folderTextBox.Text : initialDirectory,
                    ShowNewFolderButton = true
                };
                if (folderDialog.ShowDialog(dialog) == DialogResult.OK)
                    folderTextBox.Text = folderDialog.SelectedPath;
            };
            dialog.Controls.AddRange(new Control[] { folderLabel, folderTextBox, browseButton, includeSolutionCheckBox, cancelButton, compileButton });
            dialog.AcceptButton = compileButton;
            dialog.CancelButton = cancelButton;

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                outputDirectory = string.Empty;
                includeSolution = false;
                return false;
            }

            if (string.IsNullOrWhiteSpace(folderTextBox.Text))
                throw new FormatException("Choisissez un dossier de destination pour l’exécutable.");

            try
            {
                outputDirectory = System.IO.Path.GetFullPath(folderTextBox.Text.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is System.IO.PathTooLongException)
            {
                throw new FormatException($"Le dossier de destination n’est pas valide : {ex.Message}", ex);
            }

            includeSolution = includeSolutionCheckBox.Checked;
            return true;
        }

        private void CompileWithErrorHandling()
        {
            try
            {
                CompileActiveSolution(chooseOutputLocation: true);
            }
            catch (FormatException ex)
            {
                Log(ex.Message, true);
            }
            catch (System.IO.IOException ex)
            {
                Log($"Impossible d’écrire les fichiers de compilation : {ex.Message}", true);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log($"Accès refusé pendant la compilation : {ex.Message}", true);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log($"Impossible de lancer dotnet : {ex.Message}", true);
            }
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char invalid in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            name = name.Trim();
            return name.Length == 0 ? "GeodeSolution" : name;
        }

        private static string TranslateGeodeReadPrompt(string prompt)
        {
            prompt = prompt.Trim();
            if (prompt.Length >= 2 && prompt[0] == '"' && prompt[prompt.Length - 1] == '"')
                return prompt;
            return TranslateGeodeExpression(prompt);
        }

        private static string TranslateGeodeExpression(string expression)
        {
            expression = expression.Trim();
            var stringLiterals = new List<string>();
            expression = Regex.Replace(expression, @"""(?:\\.|[^""\\])*""", match =>
            {
                string token = "__GEODE_STRING_" + stringLiterals.Count + "__";
                stringLiterals.Add(match.Value);
                return token;
            });
            expression = Regex.Replace(expression, "\\b(and|&&)\\b", " && ", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, "\\b(or|\\|\\|)\\b", " || ", RegexOptions.IgnoreCase);
            expression = expression.Replace("==", "==").Replace(" != ", " != ");
            expression = Regex.Replace(expression, "\\btrue\\b", "true", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, "\\bfalse\\b", "false", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"\bread\s*\(([^()]*)\)", match =>
            {
                string argument = match.Groups[1].Value.Trim();
                return "ReadGeodeInput(" + (argument.Length == 0 ? "string.Empty" : TranslateGeodeReadPrompt(argument)) + ")";
            }, RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"\b(pi|e|tau|phi|nan)\b", match => match.Value.ToLowerInvariant() switch
            {
                "pi" => "Math.PI",
                "e" => "Math.E",
                "tau" => "(2 * Math.PI)",
                "phi" => "((1 + Math.Sqrt(5)) / 2)",
                "nan" => "double.NaN",
                _ => match.Value
            }, RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_.])(-?\d+\.\d+)(?![A-Za-z0-9_.])", "$1m");
            expression = Regex.Replace(expression, @"\babs\s*\(([^()]*)\)", "Math.Abs(Convert.ToDecimal($1))");
            expression = Regex.Replace(expression, @"\bsqrt\s*\(([^()]*)\)", "Math.Sqrt((double)Convert.ToDecimal($1))");
            expression = Regex.Replace(expression, @"\bfloor\s*\(([^()]*)\)", "Math.Floor(Convert.ToDecimal($1))");
            expression = Regex.Replace(expression, @"\bceil\s*\(([^()]*)\)", "Math.Ceiling(Convert.ToDecimal($1))");
            expression = Regex.Replace(expression, @"\bpow\s*\(([^,()]*)\s*,\s*([^()]*)\)", "Math.Pow((double)Convert.ToDecimal($1), (double)Convert.ToDecimal($2))");
            return Regex.Replace(expression, @"__GEODE_STRING_(\d+)__", match => stringLiterals[int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]);
        }

        private static string GenerateExecutableSource(string geodeSource)
        {
            var body = new System.Text.StringBuilder();
            List<GeodeLine> lines = ParseSourceLines(geodeSource);

            for (int i = 0; i < lines.Count; i++)
            {
                GeodeLine line = lines[i];
                string statement = line.Text.Trim();
                if (statement.Length == 0) continue;

                Match function = Regex.Match(statement, @"^func\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)$");
                if (function.Success)
                {
                    List<GeodeLine> functionBody = ConsumeBlock(lines, ref i, line.Number);
                    body.AppendLine("            // Fonction Geode importée : " + function.Groups[1].Value);
                    continue;
                }

                if (statement == "{") continue;

                Match loop = Regex.Match(statement, @"^loop\s*\((.*)\)$");
                if (loop.Success)
                {
                    body.AppendLine("            while (" + TranslateGeodeExpression(loop.Groups[1].Value) + ")");
                    body.AppendLine("            {");
                    continue;
                }

                Match conditional = Regex.Match(statement, @"^if\s*\((.*)\)$");
                if (conditional.Success)
                {
                    body.AppendLine("            if (" + TranslateGeodeExpression(conditional.Groups[1].Value) + ")");
                    body.AppendLine("            {");
                    continue;
                }

                Match elif = Regex.Match(statement, @"^elif\s*\((.*)\)$");
                if (elif.Success)
                {
                    body.AppendLine("            else if (" + TranslateGeodeExpression(elif.Groups[1].Value) + ")");
                    body.AppendLine("            {");
                    continue;
                }

                if (statement == "else")
                {
                    body.AppendLine("            else");
                    body.AppendLine("            {");
                    continue;
                }

                if (statement == "}")
                {
                    body.AppendLine("            }");
                    continue;
                }

                Match declaration = Regex.Match(statement, @"^(str|int|dec|bool)\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                if (declaration.Success)
                {
                    string type = declaration.Groups[1].Value;
                    string name = declaration.Groups[2].Value;
                    string expression = TranslateGeodeExpression(declaration.Groups[3].Value);
                    string csType = type switch { "str" => "string", "int" => "int", "dec" => "decimal", "bool" => "bool", _ => "object" };
                    body.AppendLine("            " + csType + " " + name + " = " + expression + ";");
                    continue;
                }

                Match assignment = Regex.Match(statement, @"^([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                if (assignment.Success)
                {
                    body.AppendLine("            " + assignment.Groups[1].Value + " = " + TranslateGeodeExpression(assignment.Groups[2].Value) + ";");
                    continue;
                }

                Match output = Regex.Match(statement, @"^write\s*\((.*)\)$", RegexOptions.IgnoreCase);
                if (output.Success)
                {
                    string argument = output.Groups[1].Value.Trim();
                    body.AppendLine(argument.Length == 0
                        ? "            Console.WriteLine();"
                        : "            Console.WriteLine(" + TranslateGeodeExpression(argument) + ");");
                    continue;
                }

                Match input = Regex.Match(statement, @"^read\s*\((.*)\)$", RegexOptions.IgnoreCase);
                if (input.Success)
                {
                    string argument = input.Groups[1].Value.Trim();
                    body.AppendLine("            _ = ReadGeodeInput(" + (argument.Length == 0 ? "string.Empty" : TranslateGeodeReadPrompt(argument)) + ");");
                    continue;
                }

                if (Regex.IsMatch(statement, @"^Start\.Sol", RegexOptions.IgnoreCase))
                    continue;

                if (statement.StartsWith("return", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (statement.StartsWith("Module.", StringComparison.OrdinalIgnoreCase))
                    continue;

                body.AppendLine("            // Instruction Geode non générée : " + statement.Replace("*/", "* /").Replace("/*", "/ *"));
            }

            return "using System;\n\ninternal static class Program\n{\n    private static void Main()\n    {\n" + body +
                "        Console.WriteLine();\n        Console.WriteLine(\"Appuyez sur une touche pour fermer...\");\n        if (!Console.IsInputRedirected) Console.ReadKey(true);\n    }\n\n    private static string ReadGeodeInput(string prompt)\n    {\n        Console.Write(prompt);\n        return Console.ReadLine() ?? string.Empty;\n    }\n}\n";
        }

        private void StartWebsite(string? sourcePath, string? sourceOverride = null)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                throw new FormatException("Enregistrez le fichier .kr avant de le lancer dans le navigateur.");

            string fullPath = System.IO.Path.GetFullPath(sourcePath);
            if (!string.Equals(System.IO.Path.GetExtension(fullPath), ".kr", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Seuls les fichiers .kr peuvent être lancés dans le navigateur.");
            if (!System.IO.File.Exists(fullPath))
                throw new FormatException($"Le script '{fullPath}' est introuvable. Enregistrez-le avant de le lancer.");

            try
            {
                string scriptDirectory = System.IO.Path.Combine(Application.UserAppDataPath, "WebPreview");
                System.IO.Directory.CreateDirectory(scriptDirectory);
                string previewPath = System.IO.Path.Combine(scriptDirectory, System.IO.Path.GetFileNameWithoutExtension(fullPath) + ".html");
                string source = sourceOverride ?? System.IO.File.ReadAllText(fullPath);
                string html = RenderKrScript(source, System.IO.Path.GetFileNameWithoutExtension(fullPath), fullPath);
                System.IO.File.WriteAllText(previewPath, html);
                Process.Start(new ProcessStartInfo { FileName = new Uri(previewPath).AbsoluteUri, UseShellExecute = true });
                Log($"Script ouvert dans le navigateur : {System.IO.Path.GetFileName(fullPath)}");
            }
            catch (Win32Exception ex)
            {
                throw new FormatException($"Impossible d’ouvrir le navigateur : {ex.Message}", ex);
            }
            catch (InvalidOperationException ex)
            {
                throw new FormatException($"Impossible d’ouvrir le script : {ex.Message}", ex);
            }
            catch (System.IO.IOException ex)
            {
                throw new FormatException($"Impossible de préparer l’aperçu du script : {ex.Message}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new FormatException($"Accès refusé pour l’aperçu du script : {ex.Message}", ex);
            }
        }

        private void ExecuteLines(List<GeodeLine> lines, ref int index, ExecutionScope scope, Dictionary<string, GeodeFunction> functions, int callDepth, string? sourcePath)
        {
            while (index < lines.Count)
            {
                if (scope.HasReturned) return;
                GeodeLine line = lines[index++];
                string statement = line.Text.Trim();
                if (statement == "}") throw new FormatException($"Ligne {line.Number}: accolade fermante inattendue.");
                if (statement == "{") throw new FormatException($"Ligne {line.Number}: bloc sans instruction d’ouverture.");

                try
                {
                    Match moduleImport = Regex.Match(statement, @"^Module\.([a-zA-Z_][a-zA-Z0-9_]*)\.gem$", RegexOptions.IgnoreCase);
                    if (moduleImport.Success)
                    {
                        string moduleName = moduleImport.Groups[1].Value;
                        string modulePath = ResolveRelatedFile(moduleName + ".gem", sourcePath);
                        LoadModuleFunctions(modulePath, moduleName, functions);
                        continue;
                    }

                    Match function = Regex.Match(statement, @"^func\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)$");
                    if (function.Success)
                    {
                        List<string> parameters = SplitArguments(function.Groups[2].Value);
                        foreach (string parameter in parameters)
                        {
                            if (!Regex.IsMatch(parameter, @"^[a-zA-Z_][a-zA-Z0-9_]*$"))
                                throw new FormatException($"Paramètre '{parameter}' invalide.");
                        }
                        functions[function.Groups[1].Value] = new GeodeFunction(parameters, ConsumeBlock(lines, ref index, line.Number));
                        continue;
                    }

                    Match loop = Regex.Match(statement, @"^loop\s*\((.*)\)$");
                    if (loop.Success)
                    {
                        List<GeodeLine> body = ConsumeBlock(lines, ref index, line.Number);
                        int iterations = 0;
                        while (!scope.HasReturned && EvaluateCondition(loop.Groups[1].Value, scope, functions, sourcePath, callDepth))
                        {
                            if (++iterations > 100000) throw new FormatException("La boucle a dépassé 100 000 répétitions.");
                            int bodyIndex = 0;
                            ExecuteLines(body, ref bodyIndex, scope, functions, callDepth, sourcePath);
                        }
                        continue;
                    }

                    Match conditional = Regex.Match(statement, @"^if\s*\((.*)\)$");
                    if (conditional.Success)
                    {
                        bool branchTaken = false;
                        List<GeodeLine> body = ConsumeBlock(lines, ref index, line.Number);
                        if (EvaluateCondition(conditional.Groups[1].Value, scope, functions, sourcePath, callDepth))
                        {
                            int bodyIndex = 0;
                            ExecuteLines(body, ref bodyIndex, scope, functions, callDepth, sourcePath);
                            branchTaken = true;
                        }

                        while (index < lines.Count)
                        {
                            GeodeLine branchLine = lines[index];
                            Match elif = Regex.Match(branchLine.Text, @"^elif\s*\((.*)\)$");
                            bool isElse = branchLine.Text.Trim() == "else";
                            if (!elif.Success && !isElse) break;

                            index++;
                            body = ConsumeBlock(lines, ref index, branchLine.Number);
                            if (!branchTaken && (isElse || EvaluateCondition(elif.Groups[1].Value, scope, functions, sourcePath, callDepth)))
                            {
                                int bodyIndex = 0;
                                ExecuteLines(body, ref bodyIndex, scope, functions, callDepth, sourcePath);
                                branchTaken = true;
                            }
                        }
                        continue;
                    }

                    Match startSolution = Regex.Match(statement, @"^Start\.Sol\s*\((.*)\)$", RegexOptions.IgnoreCase);
                    if (startSolution.Success)
                    {
                        string currentExtension = System.IO.Path.GetExtension(sourcePath ?? codeTabControl.SelectedTab?.Text ?? string.Empty);
                        if (string.Equals(currentExtension, ".kr", StringComparison.OrdinalIgnoreCase))
                            throw new FormatException("Start.Sol ne peut pas être utilisé dans un script .kr.");

                        List<string> arguments = SplitArguments(startSolution.Groups[1].Value);
                        if (arguments.Count != 1) throw new FormatException("Start.Sol attend le nom de l’OS cible, par exemple Start.Sol(\"Windows\").");
                        string targetExpression = arguments[0].Trim();
                        object targetValue = FindScope(scope, targetExpression) != null || targetExpression.StartsWith("\"", StringComparison.Ordinal)
                            ? EvaluateValue(targetExpression, scope, functions, sourcePath, callDepth)
                            : Regex.IsMatch(targetExpression, @"^[a-zA-Z_][a-zA-Z0-9_]*$")
                                ? targetExpression
                                : EvaluateValue(targetExpression, scope, functions, sourcePath, callDepth);
                        string targetOs = Convert.ToString(targetValue, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                        if (!string.Equals(targetOs, "Windows", StringComparison.OrdinalIgnoreCase))
                            throw new FormatException($"L’OS cible '{targetOs}' n’est pas pris en charge par cette version de Geode IDE.");
                        if (!OperatingSystem.IsWindows())
                            throw new FormatException("Cette version de Geode IDE ne peut lancer que des solutions Windows.");
                        CompileActiveSolution(sourcePath, GetCurrentEditor()?.Text);
                        Log($"Solution Geode préparée puis démarrée pour l’OS cible {targetOs}.");
                        continue;
                    }

                    Match returnStatement = Regex.Match(statement, @"^return(?:\s+(.+))?$");
                    if (returnStatement.Success)
                    {
                        if (scope.Parent == null) throw new FormatException("return ne peut être utilisé qu’à l’intérieur d’une fonction.");
                        scope.ReturnValue = returnStatement.Groups[1].Success
                            ? EvaluateValue(returnStatement.Groups[1].Value, scope, functions, sourcePath, callDepth)
                            : string.Empty;
                        scope.HasReturned = true;
                        return;
                    }

                    Match helpCall = Regex.Match(statement, @"^help\s*\(.*\)$", RegexOptions.IgnoreCase);
                    if (helpCall.Success)
                    {
                        object helpText = EvaluateValue(statement, scope, functions, sourcePath, callDepth);
                        AppendExecutionOutput(Convert.ToString(helpText, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                        continue;
                    }

                    Match output = Regex.Match(statement, @"^write\s*\((.*)\)$", RegexOptions.IgnoreCase);
                    if (output.Success)
                    {
                        string argument = output.Groups[1].Value.Trim();
                        object value = argument.Length == 0 ? string.Empty : EvaluateValue(argument, scope, functions, sourcePath, callDepth);
                        AppendExecutionOutput(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                        continue;
                    }

                    Match input = Regex.Match(statement, @"^read\s*\(.*\)$", RegexOptions.IgnoreCase);
                    if (input.Success)
                    {
                        EvaluateValue(statement, scope, functions, sourcePath, callDepth);
                        continue;
                    }

                    Match declaration = Regex.Match(statement, @"^(str|int|dec|bool)\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                    if (declaration.Success)
                    {
                        string type = declaration.Groups[1].Value;
                        string name = declaration.Groups[2].Value;
                        object value = ConvertToType(EvaluateValue(declaration.Groups[3].Value, scope, functions, sourcePath, callDepth), type);
                        scope.Variables[name] = value;
                        scope.Types[name] = type;
                        continue;
                    }

                    Match assignment = Regex.Match(statement, @"^([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$");
                    if (assignment.Success)
                    {
                        string name = assignment.Groups[1].Value;
                        ExecutionScope? owner = FindScope(scope, name);
                        if (owner == null) throw new FormatException($"Variable '{name}' non déclarée.");
                        owner.Variables[name] = ConvertToType(EvaluateValue(assignment.Groups[2].Value, scope, functions, sourcePath, callDepth), owner.Types[name]);
                        continue;
                    }

                    Match call = Regex.Match(statement, @"^([a-zA-Z_][a-zA-Z0-9_]*(?:\.[a-zA-Z_][a-zA-Z0-9_]*)*)\s*\((.*)\)$");
                    if (call.Success && functions.TryGetValue(call.Groups[1].Value, out GeodeFunction? geodeFunction))
                    {
                        List<object> arguments = SplitArguments(call.Groups[2].Value)
                            .Select(argument => EvaluateValue(argument, scope, functions, sourcePath, callDepth))
                            .ToList();
                        InvokeFunction(geodeFunction, arguments, scope, functions, callDepth, sourcePath);
                        continue;
                    }

                    throw new FormatException("Instruction inconnue ou syntaxe invalide.");
                }
                catch (FormatException ex)
                {
                    throw new FormatException($"Ligne {line.Number}: {ex.Message}", ex);
                }
            }
        }

        private object InvokeFunction(GeodeFunction function, IReadOnlyList<object> arguments, ExecutionScope parentScope, Dictionary<string, GeodeFunction> functions, int callDepth, string? sourcePath)
        {
            if (callDepth >= 64) throw new FormatException("Limite de 64 appels récursifs atteinte.");
            if (arguments.Count != function.Parameters.Count)
                throw new FormatException($"La fonction attend {function.Parameters.Count} paramètre(s), mais {arguments.Count} reçu(s).");

            var functionScope = new ExecutionScope(parentScope);
            for (int i = 0; i < arguments.Count; i++)
            {
                string parameter = function.Parameters[i];
                functionScope.Variables[parameter] = arguments[i];
                functionScope.Types[parameter] = GetValueType(arguments[i]);
            }

            int functionIndex = 0;
            ExecuteLines(function.Body, ref functionIndex, functionScope, functions, callDepth + 1, sourcePath);
            return functionScope.ReturnValue ?? string.Empty;
        }

        private static List<GeodeLine> ConsumeBlock(List<GeodeLine> lines, ref int index, int headerLine)
        {
            if (index >= lines.Count || lines[index].Text != "{")
                throw new FormatException($"Ligne {headerLine}: une accolade ouvrante '{{' est attendue après l’instruction.");

            index++;
            int depth = 1;
            var body = new List<GeodeLine>();
            while (index < lines.Count)
            {
                GeodeLine line = lines[index++];
                if (line.Text == "{") depth++;
                else if (line.Text == "}" && --depth == 0) return body;
                body.Add(line);
            }
            throw new FormatException($"Ligne {headerLine}: bloc non fermé, accolade '}}' manquante.");
        }

        private static ExecutionScope? FindScope(ExecutionScope scope, string name)
        {
            for (ExecutionScope? current = scope; current != null; current = current.Parent)
            {
                if (current.Variables.ContainsKey(name)) return current;
            }
            return null;
        }

        private static string GetValueType(object value)
        {
            if (value is string) return "str";
            if (value is bool) return "bool";
            if (value is int) return "int";
            if (value is decimal || value is double || value is float) return "dec";
            return "str";
        }

        private static List<string> SplitArguments(string text)
        {
            var arguments = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return arguments;

            int start = 0;
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < text.Length; i++)
            {
                char current = text[i];
                if (current == '"' && !escaped) inString = !inString;
                if (!inString)
                {
                    if (current == '(') depth++;
                    else if (current == ')') depth--;
                    else if (current == ',' && depth == 0)
                    {
                        arguments.Add(text.Substring(start, i - start).Trim());
                        start = i + 1;
                    }
                }
                if (current == '\\' && !escaped) escaped = true;
                else escaped = false;
            }

            arguments.Add(text.Substring(start).Trim());
            return arguments;
        }

        private string ReadUserInput(string prompt)
        {
            if (!string.IsNullOrEmpty(prompt))
                AppendExecutionOutput(prompt);

            using var dialog = new Form
            {
                Text = "Geode — Saisie",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                ClientSize = new Size(440, 150),
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false
            };
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(12)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));

            var promptLabel = new Label
            {
                Text = string.IsNullOrWhiteSpace(prompt) ? "Saisissez une chaîne de caractères :" : prompt,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            var inputBox = new TextBox { Dock = DockStyle.Fill };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            var confirmButton = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            var cancelButton = new Button { Text = "Annuler", DialogResult = DialogResult.Cancel, AutoSize = true };
            buttons.Controls.Add(confirmButton);
            buttons.Controls.Add(cancelButton);
            layout.Controls.Add(promptLabel, 0, 0);
            layout.Controls.Add(inputBox, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = confirmButton;
            dialog.CancelButton = cancelButton;
            dialog.Shown += (sender, args) => inputBox.Focus();
            ApplyThemeTo(dialog);

            if (dialog.ShowDialog(this) != DialogResult.OK)
                throw new OperationCanceledException("La saisie a été annulée par l’utilisateur.");

            AppendExecutionOutput(inputBox.Text);
            return inputBox.Text;
        }

        private object EvaluateValue(string expression, ExecutionScope scope, Dictionary<string, GeodeFunction>? functions = null, string? sourcePath = null, int callDepth = 0)
        {
            expression = StripOuterParentheses(expression.Trim());
            if (expression.Length == 0) throw new FormatException("Expression vide.");
            if (expression.Length >= 2 && expression[0] == '"' && expression[expression.Length - 1] == '"')
                return expression.Substring(1, expression.Length - 2);
            if (decimal.TryParse(expression, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal number))
                return number;
            if (bool.TryParse(expression, out bool boolean)) return boolean;
            if (GeodeLibrary.TryGetConstant(expression, out object constant)) return constant;

            foreach (string[] operators in new[]
            {
                new[] { "or", "||", "?" },
                new[] { "xor", "|" },
                new[] { "and", "&&", "&" },
                new[] { "==", "!=", ">=", "<=", ">", "<" },
                new[] { "+", "-" },
                new[] { "*", "/", "%" }
            })
            {
                int operatorIndex = FindTopLevelOperator(expression, operators, fromRight: true);
                if (operatorIndex < 0) continue;
                string operation = operators.First(op => IsOperatorAt(expression, operatorIndex, op));
                object left = EvaluateValue(expression.Substring(0, operatorIndex), scope, functions, sourcePath, callDepth);
                object right = EvaluateValue(expression.Substring(operatorIndex + operation.Length), scope, functions, sourcePath, callDepth);
                return ApplyBinaryOperator(left, operation, right);
            }

            if (FindTopLevelWordOperator(expression, "not") == 0)
                return !RequireBoolean(EvaluateValue(expression.Substring(3), scope, functions, sourcePath, callDepth), "not");
            if (expression.StartsWith("!", StringComparison.Ordinal))
                return !RequireBoolean(EvaluateValue(expression.Substring(1), scope, functions, sourcePath, callDepth), "!");
            if (expression[0] == '-')
            {
                object operand = EvaluateValue(expression.Substring(1), scope, functions, sourcePath, callDepth);
                return operand is double nanOperand && double.IsNaN(nanOperand)
                    ? double.NaN
                    : -RequireNumber(operand, "-");
            }

            Match functionCall = Regex.Match(expression, @"^([a-zA-Z_][a-zA-Z0-9_]*(?:\.[a-zA-Z_][a-zA-Z0-9_]*)*)\s*\((.*)\)$");
            if (functionCall.Success)
            {
                if (string.Equals(functionCall.Groups[1].Value, "read", StringComparison.OrdinalIgnoreCase))
                {
                    List<string> inputArguments = SplitArguments(functionCall.Groups[2].Value);
                    if (inputArguments.Count > 1 || inputArguments.Count == 1 && inputArguments[0].Length == 0)
                        throw new FormatException("read accepte zéro argument ou une invite de saisie.");
                    string prompt = inputArguments.Count == 0
                        ? string.Empty
                        : Convert.ToString(EvaluateValue(inputArguments[0], scope, functions, sourcePath, callDepth), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                    return ReadUserInput(prompt);
                }

                List<object> arguments;
                if (string.Equals(functionCall.Groups[1].Value, "help", StringComparison.OrdinalIgnoreCase))
                {
                    string helpArgument = functionCall.Groups[2].Value.Trim();
                    arguments = helpArgument.Length == 0
                        ? new List<object>()
                        : new List<object> { helpArgument.Length >= 2 && helpArgument[0] == '\"' && helpArgument[helpArgument.Length - 1] == '\"'
                            ? helpArgument.Substring(1, helpArgument.Length - 2)
                            : helpArgument };
                }
                else
                {
                    arguments = SplitArguments(functionCall.Groups[2].Value)
                        .Select(argument => EvaluateValue(argument, scope, functions, sourcePath, callDepth))
                        .ToList();
                }
                if (GeodeLibrary.TryInvoke(functionCall.Groups[1].Value, arguments, out object result))
                    return result;
                if (functions != null && functions.TryGetValue(functionCall.Groups[1].Value, out GeodeFunction? geodeFunction))
                    return InvokeFunction(geodeFunction, arguments, scope, functions, callDepth, sourcePath);
            }

            ExecutionScope? owner = FindScope(scope, expression);
            if (owner != null) return owner.Variables[expression];
            throw new FormatException($"Valeur '{expression}' inconnue.");
        }

        private static object ApplyBinaryOperator(object left, string operation, object right)
        {
            if (IsNaN(left) || IsNaN(right))
            {
                if (operation == "==") return false;
                if (operation == "!=") return true;
                if (operation is ">" or "<" or ">=" or "<=") return false;
                if (operation is "+" or "-" or "*" or "/" or "%") return double.NaN;
            }

            if (operation == "or" || operation == "||" || operation == "?")
                return RequireBoolean(left, operation) || RequireBoolean(right, operation);
            if (operation == "and" || operation == "&&" || operation == "&")
                return RequireBoolean(left, operation) && RequireBoolean(right, operation);
            if (operation == "xor" || operation == "|")
                return RequireBoolean(left, operation) ^ RequireBoolean(right, operation);

            if (operation == "==") return Equals(left, right) || CompareValues(left, right) == 0;
            if (operation == "!=") return !(Equals(left, right) || CompareValues(left, right) == 0);
            if (operation == ">") return CompareValues(left, right) > 0;
            if (operation == "<") return CompareValues(left, right) < 0;
            if (operation == ">=") return CompareValues(left, right) >= 0;
            if (operation == "<=") return CompareValues(left, right) <= 0;

            if (operation == "+" && (left is string || right is string))
                return Convert.ToString(left, System.Globalization.CultureInfo.InvariantCulture) + Convert.ToString(right, System.Globalization.CultureInfo.InvariantCulture);

            decimal leftNumber = RequireNumber(left, operation);
            decimal rightNumber = RequireNumber(right, operation);
            try
            {
                return operation switch
                {
                    "+" => leftNumber + rightNumber,
                    "-" => leftNumber - rightNumber,
                    "*" => leftNumber * rightNumber,
                    "/" when rightNumber != 0 => leftNumber / rightNumber,
                    "/" => throw new FormatException("Division par zéro."),
                    "%" when rightNumber != 0 => leftNumber % rightNumber,
                    "%" => throw new FormatException("Modulo par zéro."),
                    _ => throw new FormatException($"Opérateur '{operation}' non pris en charge.")
                };
            }
            catch (OverflowException)
            {
                throw new FormatException("Le résultat du calcul dépasse les limites numériques.");
            }
        }

        private static bool IsNaN(object value)
        {
            return value is double number && double.IsNaN(number);
        }

        private static int CompareValues(object left, object right)
        {
            if (left is bool || right is bool)
            {
                if (left is bool leftBoolean && right is bool rightBoolean)
                    return leftBoolean.CompareTo(rightBoolean);
                throw new FormatException("Les valeurs booléennes ne peuvent être comparées qu’à d’autres valeurs booléennes.");
            }
            if (left is string || right is string)
                return string.Compare(Convert.ToString(left, System.Globalization.CultureInfo.InvariantCulture), Convert.ToString(right, System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            return RequireNumber(left, "comparaison").CompareTo(RequireNumber(right, "comparaison"));
        }

        private static decimal RequireNumber(object value, string operation)
        {
            if (value is decimal number) return number;
            if (value is int integer) return integer;
            throw new FormatException($"L’opérateur '{operation}' attend des nombres.");
        }

        private static bool RequireBoolean(object value, string operation)
        {
            if (value is bool boolean) return boolean;
            throw new FormatException($"L’opérateur '{operation}' attend des valeurs booléennes.");
        }

        private bool EvaluateCondition(string expression, ExecutionScope scope, Dictionary<string, GeodeFunction> functions, string? sourcePath, int callDepth)
        {
            object result = EvaluateValue(expression, scope, functions, sourcePath, callDepth);
            if (result is bool boolean) return boolean;
            throw new FormatException("La condition doit être booléenne ou utiliser un opérateur de comparaison.");
        }

        private static string StripOuterParentheses(string expression)
        {
            while (expression.Length >= 2 && expression[0] == '(' && expression[expression.Length - 1] == ')' && IsOuterParentheses(expression))
                expression = expression.Substring(1, expression.Length - 2).Trim();
            return expression;
        }

        private static bool IsOuterParentheses(string expression)
        {
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < expression.Length; i++)
            {
                char current = expression[i];
                if (current == '"' && !escaped) inString = !inString;
                if (!inString)
                {
                    if (current == '(') depth++;
                    else if (current == ')' && --depth == 0 && i < expression.Length - 1) return false;
                }
                if (current == '\\' && !escaped) escaped = true;
                else escaped = false;
            }
            return depth == 0;
        }

        private static int FindTopLevelOperator(string expression, string[] operators, bool fromRight = false)
        {
            var matches = new List<(int Index, string Operator)>();
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < expression.Length; i++)
            {
                char current = expression[i];
                if (current == '"' && !escaped) inString = !inString;
                if (!inString)
                {
                    if (current == '(') depth++;
                    else if (current == ')') depth--;
                    if (depth == 0)
                    {
                        foreach (string operation in operators)
                        {
                            if (IsOperatorAt(expression, i, operation))
                            {
                                if ((operation == "+" || operation == "-") && IsUnaryOperatorPosition(expression, i)) continue;
                                matches.Add((i, operation));
                                i += operation.Length - 1;
                                break;
                            }
                        }
                    }
                }
                if (current == '\\' && !escaped) escaped = true;
                else escaped = false;
            }
            if (matches.Count == 0) return -1;
            return fromRight ? matches[matches.Count - 1].Index : matches[0].Index;
        }

        private static bool IsOperatorAt(string expression, int index, string operation)
        {
            if (index + operation.Length > expression.Length || string.Compare(expression, index, operation, 0, operation.Length, StringComparison.Ordinal) != 0)
                return false;
            if (operation == "and" || operation == "or" || operation == "xor" || operation == "not")
            {
                bool leftBoundary = index == 0 || !char.IsLetterOrDigit(expression[index - 1]) && expression[index - 1] != '_';
                int end = index + operation.Length;
                bool rightBoundary = end == expression.Length || !char.IsLetterOrDigit(expression[end]) && expression[end] != '_';
                return leftBoundary && rightBoundary;
            }
            if (operation == "?")
                return true;
            if (operation == "|")
                return (index == 0 || expression[index - 1] != '|') && (index + 1 >= expression.Length || expression[index + 1] != '|');
            if (operation == "&")
                return (index == 0 || expression[index - 1] != '&') && (index + 1 >= expression.Length || expression[index + 1] != '&');
            if (operation == "=" || operation == ">" || operation == "<" || operation == "!")
                return index + 1 >= expression.Length || expression[index + 1] != '=';
            return true;
        }

        private static bool IsUnaryOperatorPosition(string expression, int index)
        {
            int previous = index - 1;
            while (previous >= 0 && char.IsWhiteSpace(expression[previous])) previous--;
            return previous < 0 || "(,+-*/%<>=!&|?".IndexOf(expression[previous]) >= 0;
        }

        private static int FindTopLevelWordOperator(string expression, string operation)
        {
            int index = FindTopLevelOperator(expression, new[] { operation });
            return index;
        }

        private static object ConvertToType(object value, string type)
        {
            try
            {
                return type switch
                {
                    "str" => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                    "int" => Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture),
                    "dec" => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture),
                    "bool" => Convert.ToBoolean(value, System.Globalization.CultureInfo.InvariantCulture),
                    _ => throw new FormatException($"Type '{type}' non pris en charge.")
                };
            }
            catch (FormatException)
            {
                throw new FormatException($"La valeur n’est pas compatible avec le type '{type}'.");
            }
            catch (InvalidCastException)
            {
                throw new FormatException($"La valeur n’est pas compatible avec le type '{type}'.");
            }
            catch (OverflowException)
            {
                throw new FormatException($"La valeur dépasse les limites du type '{type}'.");
            }
        }

        private void DebugCode()
        {
            RunCode();
            Log("Mode débogage : exécution terminée.");
        }

        private void Log(string message, bool isError = false)
        {
            if (consoleBox == null) return;
            consoleBox.SelectionStart = consoleBox.TextLength;
            consoleBox.SelectionColor = isError ? Color.OrangeRed : Color.LightGreen;
            consoleBox.AppendText(message + Environment.NewLine);
            consoleBox.SelectionColor = consoleBox.ForeColor;
        }
    }
}