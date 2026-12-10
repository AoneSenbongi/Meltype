// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.Text;
using Meltype.Composition;

namespace Meltype.UI;

public sealed class NazunaDiagnosticsForm : Form
{
    private readonly TextBox _text;
    private readonly System.Windows.Forms.Timer _timer;

    public NazunaDiagnosticsForm()
    {
        Text = "Nazuna の変換診断";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 600);
        Font = new Font("Yu Gothic UI", 9F);

        _text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9F),
        };
        var copy = new Button { Text = "コピー", AutoSize = true };
        copy.Click += (_, _) => { if (_text.TextLength > 0) Clipboard.SetText(_text.Text); };
        var clear = new Button { Text = "記録を消去", AutoSize = true };
        clear.Click += (_, _) => { NazunaDiagnostics.Clear(); RefreshEntries(); };
        var note = new Label { Text = "直近300件を表示。読みと候補文字列をこのPCに保存します（プライベート欄は記録しません）。", AutoSize = true, Padding = new Padding(4, 7, 12, 0) };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(6, 4, 6, 0) };
        top.Controls.AddRange([note, copy, clear]);
        Controls.Add(_text);
        Controls.Add(top);

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => RefreshEntries();
        _timer.Start();
        RefreshEntries();
    }

    private void RefreshEntries()
    {
        var builder = new StringBuilder();
        foreach (var entry in NazunaDiagnostics.ReadRecent())
        {
            builder.Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("  ").Append(entry.Status);
            if (entry.ElapsedMs is { } elapsed) builder.Append("  client=").Append(elapsed).Append("ms");
            if (entry.ServerElapsedMs is { } server) builder.Append("  server=").Append(server).Append("ms");
            if (entry.Outcome is { Length: > 0 } outcome) builder.Append("  outcome=").Append(outcome);
            if (entry.ClauseCount is { } clauses) builder.Append("  clauses=").Append(clauses);
            if (entry.CandidateCount is { } candidates) builder.Append("  candidates=").Append(candidates);
            if (entry.EligibleClauseCount is { } eligible) builder.Append("  eligible=").Append(eligible);
            if (entry.ProcessedClauseCount is { } processed) builder.Append("  processed=").Append(processed);
            if (entry.ChangedClauseCount is { } changed) builder.Append("  changed=").Append(changed);
            builder.AppendLine();
            foreach (var clause in entry.Clauses)
            {
                builder.Append("  読み: ").AppendLine(clause.Reading);
                builder.Append("  前:   ").AppendLine(string.Join(" | ", clause.Before));
                builder.Append("  後:   ").AppendLine(string.Join(" | ", clause.After));
            }
            builder.AppendLine();
        }
        var text = builder.Length == 0 ? "まだNazunaの診断記録はありません。" : builder.ToString();
        if (_text.Text == text) return;
        _text.Text = text;
        _text.SelectionStart = _text.TextLength;
        _text.ScrollToCaret();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        base.OnFormClosed(e);
    }
}
