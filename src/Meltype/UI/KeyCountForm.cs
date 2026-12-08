// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数 (トレイの「打鍵数...」)。typect (タイプ数カウンター) のように、合計・今日・キーごと・日ごとの打鍵数を見せる。
/// 公式版の KeyCountForm を、本 Fork の UI (WinForms) に合わせて作り直したもの。数える本体は Meltype.Core の KeyCounter。
/// </summary>
internal sealed class KeyCountForm : Form
{
    private readonly MeltypeEngine _engine;
    private readonly Label _summary = new() { AutoSize = true };
    private readonly Panel _chart = new() { Height = 110, Dock = DockStyle.Top };
    private readonly ListView _days = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill };
    private readonly ListView _keys = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private long[] _hours = new long[24];

    public KeyCountForm(MeltypeEngine engine)
    {
        _engine = engine;
        Text = "Meltype 打鍵数";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(640, 600);
        MinimumSize = new Size(520, 420);
        Font = new Font("Yu Gothic UI", 9F);

        _days.Columns.Add("日付", 110);
        _days.Columns.Add("打鍵数", 90, HorizontalAlignment.Right);
        _keys.Columns.Add("キー", 110);
        _keys.Columns.Add("回数", 90, HorizontalAlignment.Right);

        var daysLabel = new Label { Text = "日ごとの打鍵数", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        var keysLabel = new Label { Text = "キーごとの打鍵数 (多い順)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        var daysPanel = new Panel { Dock = DockStyle.Fill };
        daysPanel.Controls.Add(_days);
        daysPanel.Controls.Add(daysLabel);
        _days.Top = 22;
        var keysPanel = new Panel { Dock = DockStyle.Fill };
        keysPanel.Controls.Add(_keys);
        keysPanel.Controls.Add(keysLabel);
        _keys.Top = 22;

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 300 };
        split.Panel1.Controls.Add(daysPanel);
        split.Panel2.Controls.Add(keysPanel);

        var chartLabel = new Label { Text = "時刻ごとの打鍵数", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Dock = DockStyle.Top };
        _chart.Paint += OnChartPaint;

        var refresh = new Button { Text = "更新", AutoSize = true };
        refresh.Click += (_, _) => RefreshCounts();
        var importClipboard = new Button { Text = "クリップボードから取り込む", AutoSize = true };
        importClipboard.Click += (_, _) => ImportClipboard();
        var importFile = new Button { Text = "typectファイルから取り込む", AutoSize = true };
        importFile.Click += (_, _) => ImportFile();
        var reset = new Button { Text = "0に戻す", AutoSize = true };
        reset.Click += (_, _) => ResetCounts();
        var close = new Button { Text = "閉じる", AutoSize = true };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(6, 4, 6, 0) };
        buttons.Controls.AddRange([refresh, importClipboard, importFile, reset, close]);

        var top = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 8, 10, 4) };
        top.Controls.Add(_summary);

        Controls.Add(split);
        Controls.Add(buttons);
        Controls.Add(_chart);
        Controls.Add(chartLabel);
        Controls.Add(top);

        _timer.Tick += (_, _) => { if (!IsDisposed) RefreshCounts(); };
        _timer.Start();
        RefreshCounts();
    }

    private void RefreshCounts()
    {
        var counter = _engine.KeyCounter;
        var today = DateTime.Today;
        var analysis = counter.Analyze(today);
        _hours = analysis.Hours;
        _chart.Invalidate();

        var lines = new List<string>
        {
            $"総打鍵数: {counter.Total:N0}    今日: {counter.OnDay(today):N0}",
        };
        if (analysis.ActiveDays > 0)
        {
            lines.Add($"打った日: {analysis.ActiveDays} 日    1日の平均: {analysis.DailyAverage:N0}    連続: {analysis.Streak} 日");
            if (analysis.BestDay is not null) lines.Add($"いちばん打った日: {analysis.BestDay} ({analysis.BestDayCount:N0})");
            lines.Add($"直近7日: {analysis.Last7Days:N0}    その前7日: {analysis.Previous7Days:N0}"
                + (analysis.Previous7Days > 0 ? $"    ({(double)analysis.Last7Days / analysis.Previous7Days:P0})" : ""));
            if (analysis.PeakHour >= 0) lines.Add($"よく打つ時間帯: {analysis.PeakHour}時台");
            lines.Add($"左手の割合: {analysis.LeftHandShare:P0}    打ち直し (BackSpace/Delete): {analysis.CorrectionShare:P0}    Space: {analysis.SpaceShare:P0}    修飾キー: {analysis.ModifierShare:P0}");
        }
        else
        {
            lines.Add("まだ打鍵数は数えられていません。設定「打鍵数」が「数えない」になっている場合は、設定画面で「数える」にしてください。");
        }
        _summary.Text = string.Join("\r\n", lines);

        _days.BeginUpdate();
        _days.Items.Clear();
        foreach (var (day, count) in counter.RecentDays().Take(60))
        {
            var item = new ListViewItem(day);
            item.SubItems.Add(count.ToString("N0"));
            _days.Items.Add(item);
        }
        _days.EndUpdate();

        _keys.BeginUpdate();
        _keys.Items.Clear();
        foreach (var (key, count) in counter.TopKeys().Take(40))
        {
            var item = new ListViewItem(key);
            item.SubItems.Add(count.ToString("N0"));
            _keys.Items.Add(item);
        }
        _keys.EndUpdate();
    }

    private void OnChartPaint(object? sender, PaintEventArgs e)
    {
        var max = _hours.Length > 0 ? _hours.Max() : 0;
        var width = Math.Max(1, _chart.ClientSize.Width - 48);
        var height = Math.Max(1, _chart.ClientSize.Height - 22);
        var brush = new SolidBrush(Color.FromArgb(70, 130, 200));
        var axisPen = new Pen(Color.Gray);
        try
        {
            e.Graphics.DrawLine(axisPen, 36, 4, 36, 4 + height);
            e.Graphics.DrawLine(axisPen, 36, 4 + height, 36 + width, 4 + height);
            e.Graphics.DrawString(max.ToString("N0"), Font, Brushes.Gray, 0, 2);
            for (var h = 0; h < _hours.Length; h++)
            {
                var barHeight = max == 0 ? 0 : (int)(_hours[h] * (double)height / max);
                var x = 36 + h * width / 24;
                var w = Math.Max(1, width / 24 - 2);
                if (barHeight > 0) e.Graphics.FillRectangle(brush, x, 4 + height - barHeight, w, barHeight);
                if (h % 3 == 0) e.Graphics.DrawString(h.ToString(), Font, Brushes.Gray, x - 4, 6 + height);
            }
        }
        finally
        {
            brush.Dispose();
            axisPen.Dispose();
        }
    }

    private void ImportClipboard()
    {
        if (!Clipboard.ContainsText())
        {
            MessageBox.Show(this, "クリップボードにテキストがありません。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ShowImportResult(_engine.KeyCounter.Import(Clipboard.GetText()));
    }

    private void ImportFile()
    {
        using var dialog = new OpenFileDialog { Title = "typect の保存ファイル (またはテキスト)", Filter = "すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ShowImportResult(_engine.KeyCounter.ImportFile(File.ReadAllBytes(dialog.FileName)));
    }

    private void ShowImportResult(KeyCounter.ImportResult result)
    {
        if (result.Duplicate)
            MessageBox.Show(this, "同じ内容は前に取り込み済みだったため、何も足しませんでした。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        else if (result.Total > 0)
            MessageBox.Show(this, $"{result.Total:N0} 打を引き継ぎました (キー {result.Keys} 種類・{result.Days} 日分)。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
            MessageBox.Show(this, "打鍵数を読み取れませんでした。「キー名 回数」の形か確かめてください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _engine.KeyCounter.Save();
        RefreshCounts();
    }

    private void ResetCounts()
    {
        if (MessageBox.Show(this, "打鍵数をすべて 0 に戻しますか?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _engine.KeyCounter.Reset();
        _engine.KeyCounter.Save();
        RefreshCounts();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        _engine.KeyCounter.Save();
        base.OnFormClosed(e);
    }
}
