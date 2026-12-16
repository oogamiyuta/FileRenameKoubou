Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' メイン画面(無料版)。フォルダを選ぶと変更前/後プレビューを表示し、
''' 衝突がなければ実行できる。実行後は履歴から元に戻せる。
''' 有料版はこの画面を継承し、追加パネルとプレビュー生成を差し替える。
''' </summary>
Public Class MainForm
    Inherits Form

    Protected _settings As AppSettings
    Protected _history As HistoryStore
    Protected _files As New List(Of String)
    Protected _plan As New List(Of RenamePlanItem)
    Protected _droppedFiles As List(Of String) = Nothing

    Protected _folderText As TextBox
    Protected _modeSequence As RadioButton
    Protected _modeReplace As RadioButton
    Protected _modeDate As RadioButton
    Protected _modeTemplate As RadioButton
    Protected _templateText As TextBox
    Protected _execButton As Button
    Protected _prefixText As TextBox
    Protected _suffixText As TextBox
    Protected _startNum As NumericUpDown
    Protected _stepNum As NumericUpDown
    Protected _digitsNum As NumericUpDown
    Protected _keepOriginalCheck As CheckBox
    Protected _findText As TextBox
    Protected _replaceText As TextBox
    Protected _caseCheck As CheckBox
    Protected _dateFormatText As TextBox
    Protected _autoNumberCheck As CheckBox
    Protected _grid As DataGridView
    Protected _statusLabel As Label
    Protected _editionNotice As Label
    Protected _extraPanel As FlowLayoutPanel
    Protected _extraRow As RowStyle
    Protected _historyCombo As ComboBox

    Private _loading As Boolean = True

    Public Sub New(Optional initialPaths As List(Of String) = Nothing)
        _settings = SettingsStore.LoadSettings()
        _history = HistoryStore.Load(HistoryStore.DefaultPath())
        BuildUi()
        ApplyRule(_settings.Rule)
        _folderText.Text = _settings.LastFolder
        _loading = False
        RefreshHistoryCombo()
        If initialPaths IsNot Nothing AndAlso initialPaths.Count > 0 Then
            ' 「送る」・引数起動で渡されたファイル/フォルダを取り込む
            AcceptIntakePaths(initialPaths)
        ElseIf _settings.LastFolder <> "" AndAlso Directory.Exists(_settings.LastFolder) Then
            RefreshFileList()
        Else
            SetStatus("フォルダを選ぶか、ファイル/フォルダをドラッグ&ドロップしてください。")
        End If
        Dim recoverable = _history.RecoverableEntries()
        If recoverable.Count > 0 Then
            SetStatus($"途中失敗・実行中のままの履歴が{recoverable.Count}件あります。" &
                      "履歴で「(途中失敗・要確認)」を選んで元に戻せます。")
        End If
    End Sub

    ''' <summary>
    ''' ドロップ・「送る」・引数起動で渡されたパスを取り込む。
    ''' 単一フォルダはフォルダ表示、それ以外は展開したファイル一覧として扱う。
    ''' </summary>
    Public Sub AcceptIntakePaths(paths As List(Of String))
        If paths Is Nothing OrElse paths.Count = 0 Then Return
        If paths.Count = 1 AndAlso Directory.Exists(paths(0)) Then
            _droppedFiles = Nothing
            _folderText.Text = paths(0)
        Else
            _droppedFiles = ExpandIntakePaths(paths)
            _folderText.Text = "(取り込んだファイル)"
        End If
        RefreshFileList()
        If _droppedFiles IsNot Nothing Then
            SetStatus($"取り込み: {_droppedFiles.Count}件のファイルを対象にしました。")
        End If
    End Sub

    ''' <summary>取り込み時のフォルダ展開。有料版で再帰展開に差し替え可能。</summary>
    Protected Overridable Function ExpandIntakePaths(paths As List(Of String)) As List(Of String)
        Return PathIntake.ExpandIntake(paths, recursive:=False)
    End Function

    ' ---------- UI構築 ----------

    Private Sub BuildUi()
        Text = $"一括リネーム工房 ({EditionGate.DisplayName})"
        Size = New Size(1120, 740)
        MinimumSize = New Size(920, 600)
        StartPosition = FormStartPosition.CenterScreen
        AllowDrop = True
        AddHandler DragEnter, AddressOf HandleDragEnter
        AddHandler DragDrop, AddressOf HandleDragDrop
        AddHandler FormClosing, AddressOf HandleFormClosing

        Dim root As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 7,
            .Padding = New Padding(8)}
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 38))   ' フォルダ
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 192))  ' ルール
        _extraRow = New RowStyle(SizeType.Absolute, 0)            ' 有料版追加パネル
        root.RowStyles.Add(_extraRow)
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))   ' 版の案内
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))   ' プレビュー
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 44))   ' 操作
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 26))   ' 状態
        Controls.Add(root)

        ' フォルダ行
        Dim folderRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .WrapContents = False}
        folderRow.Controls.Add(MakeLabel("対象フォルダ:"))
        _folderText = New TextBox With {.Width = 620, .Margin = New Padding(0, 5, 6, 0)}
        folderRow.Controls.Add(_folderText)
        folderRow.Controls.Add(MakeButton("フォルダを選ぶ", AddressOf OnPickFolder))
        folderRow.Controls.Add(MakeButton("再読み込み", Sub() RefreshFileList()))
        folderRow.Controls.Add(MakeButton("「送る」に登録/解除", AddressOf OnToggleSendTo))
        root.Controls.Add(folderRow, 0, 0)

        ' ルール
        Dim ruleBox As New GroupBox With {.Text = "リネームルール", .Dock = DockStyle.Fill}
        Dim ruleFlow As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown,
            .WrapContents = False, .Padding = New Padding(6)}
        ruleBox.Controls.Add(ruleFlow)
        root.Controls.Add(ruleBox, 0, 1)

        Dim modeRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        _modeSequence = New RadioButton With {.Text = "連番", .Checked = True, .AutoSize = True}
        _modeReplace = New RadioButton With {.Text = "置換", .AutoSize = True}
        _modeDate = New RadioButton With {.Text = "日付(更新日時)", .AutoSize = True}
        _modeTemplate = New RadioButton With {.Text = "テンプレート", .AutoSize = True}
        For Each rb In {_modeSequence, _modeReplace, _modeDate, _modeTemplate}
            AddHandler rb.CheckedChanged, AddressOf OnRuleChanged
            modeRow.Controls.Add(rb)
        Next
        ruleFlow.Controls.Add(modeRow)

        Dim seqRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        _prefixText = MakeTextBox(140)
        _suffixText = MakeTextBox(100)
        _startNum = MakeNumber(0, 999999, 1)
        _stepNum = MakeNumber(1, 9999, 1)
        _digitsNum = MakeNumber(1, 10, 3)
        _keepOriginalCheck = New CheckBox With {
            .Text = "元の名前を残す", .AutoSize = True, .Margin = New Padding(8, 6, 0, 0)}
        seqRow.Controls.Add(MakeLabel("先頭:"))
        seqRow.Controls.Add(_prefixText)
        seqRow.Controls.Add(MakeLabel("開始:"))
        seqRow.Controls.Add(_startNum)
        seqRow.Controls.Add(MakeLabel("増分:"))
        seqRow.Controls.Add(_stepNum)
        seqRow.Controls.Add(MakeLabel("桁数:"))
        seqRow.Controls.Add(_digitsNum)
        seqRow.Controls.Add(MakeLabel("末尾:"))
        seqRow.Controls.Add(_suffixText)
        seqRow.Controls.Add(_keepOriginalCheck)
        ruleFlow.Controls.Add(seqRow)

        Dim repRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        _findText = MakeTextBox(200)
        _replaceText = MakeTextBox(200)
        _caseCheck = New CheckBox With {
            .Text = "大文字小文字を区別", .AutoSize = True, .Margin = New Padding(8, 6, 0, 0)}
        repRow.Controls.Add(MakeLabel("置換: 検索:"))
        repRow.Controls.Add(_findText)
        repRow.Controls.Add(MakeLabel("置換後:"))
        repRow.Controls.Add(_replaceText)
        repRow.Controls.Add(_caseCheck)
        ruleFlow.Controls.Add(repRow)

        Dim dateRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        _dateFormatText = MakeTextBox(200)
        _dateFormatText.Text = "yyyyMMdd_HHmmss"
        _autoNumberCheck = New CheckBox With {
            .Text = "同名になったら連番を付ける", .Checked = True,
            .AutoSize = True, .Margin = New Padding(8, 6, 0, 0)}
        dateRow.Controls.Add(MakeLabel("日付の書式:"))
        dateRow.Controls.Add(_dateFormatText)
        dateRow.Controls.Add(MakeLabel("(例 yyyyMMdd_HHmmss、先頭/末尾は連番欄と共通)"))
        dateRow.Controls.Add(_autoNumberCheck)
        ruleFlow.Controls.Add(dateRow)

        Dim tplRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        _templateText = MakeTextBox(300)
        _templateText.Text = "{parent}_{seq:001}"
        tplRow.Controls.Add(MakeLabel("テンプレート:"))
        tplRow.Controls.Add(_templateText)
        tplRow.Controls.Add(MakeLabel(
            "({seq:001} {modified:yyyyMMdd} {created:yyyyMMdd} {parent} {name} {ext}、拡張子は自動)"))
        ruleFlow.Controls.Add(tplRow)

        For Each tb In {_prefixText, _suffixText, _findText, _replaceText,
                        _dateFormatText, _templateText}
            AddHandler tb.TextChanged, AddressOf OnRuleChanged
        Next
        For Each nud In {_startNum, _stepNum, _digitsNum}
            AddHandler nud.ValueChanged, AddressOf OnRuleChanged
        Next
        AddHandler _keepOriginalCheck.CheckedChanged, AddressOf OnRuleChanged
        AddHandler _caseCheck.CheckedChanged, AddressOf OnRuleChanged
        AddHandler _autoNumberCheck.CheckedChanged, AddressOf OnRuleChanged

        ' 有料版追加パネル(無料版では非表示)
        _extraPanel = New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .WrapContents = True, .Visible = False}
        root.Controls.Add(_extraPanel, 0, 2)

        _editionNotice = New Label With {
            .Dock = DockStyle.Fill, .AutoSize = False,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Text = "無料版: 連番・置換・日付(更新日時)・プレビュー・元に戻すが使えます。" &
                    "有料版では撮影日時(EXIF)命名・正規表現置換・ルール保存・サブフォルダ一括処理が使えます。"}
        root.Controls.Add(_editionNotice, 0, 3)

        ' プレビュー
        _grid = New DataGridView With {
            .Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False,
            .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
            .SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .HeaderText = "フォルダ", .FillWeight = 28})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .HeaderText = "変更前", .FillWeight = 24})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .HeaderText = "変更後", .FillWeight = 24})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .HeaderText = "状態", .FillWeight = 10})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .HeaderText = "メモ", .FillWeight = 14})
        _grid.AllowDrop = True
        AddHandler _grid.DragEnter, AddressOf HandleDragEnter
        AddHandler _grid.DragDrop, AddressOf HandleDragDrop
        root.Controls.Add(_grid, 0, 4)

        ' 操作行
        Dim actionRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .WrapContents = False}
        _execButton = MakeButton("リネーム実行", AddressOf OnExecute)
        _execButton.Font = New Font(Font, FontStyle.Bold)
        actionRow.Controls.Add(_execButton)
        actionRow.Controls.Add(MakeLabel("  履歴:"))
        _historyCombo = New ComboBox With {
            .DropDownStyle = ComboBoxStyle.DropDownList, .Width = 260,
            .Margin = New Padding(0, 6, 6, 0)}
        actionRow.Controls.Add(_historyCombo)
        actionRow.Controls.Add(MakeButton("選んだ履歴を元に戻す", AddressOf OnUndo))
        root.Controls.Add(actionRow, 0, 5)

        _statusLabel = New Label With {
            .Dock = DockStyle.Fill, .AutoSize = False,
            .TextAlign = ContentAlignment.MiddleLeft}
        root.Controls.Add(_statusLabel, 0, 6)
    End Sub

    Protected Function MakeLabel(text As String) As Label
        Return New Label With {
            .Text = text, .AutoSize = True, .Margin = New Padding(4, 8, 2, 0)}
    End Function

    Protected Function MakeButton(text As String, handler As EventHandler) As Button
        Dim b As New Button With {
            .Text = text, .AutoSize = True, .Margin = New Padding(0, 4, 6, 0),
            .Padding = New Padding(8, 2, 8, 2)}
        AddHandler b.Click, handler
        Return b
    End Function

    Private Function MakeTextBox(width As Integer) As TextBox
        Return New TextBox With {.Width = width, .Margin = New Padding(0, 5, 6, 0)}
    End Function

    Private Function MakeNumber(min As Integer, max As Integer, value As Integer) As NumericUpDown
        Return New NumericUpDown With {
            .Minimum = min, .Maximum = max, .Value = value, .Width = 72,
            .Margin = New Padding(0, 5, 6, 0)}
    End Function

    ' ---------- ルール ----------

    Protected Function CurrentMode() As RenameMode
        If _modeReplace.Checked Then Return RenameMode.Replace
        If _modeDate.Checked Then Return RenameMode.DateTime
        If _modeTemplate.Checked Then Return RenameMode.Template
        Return RenameMode.Sequence
    End Function

    Protected Function CurrentRule() As RenameRule
        Return New RenameRule With {
            .Mode = CurrentMode(),
            .Prefix = _prefixText.Text, .Suffix = _suffixText.Text,
            .StartNumber = CInt(_startNum.Value),
            .StepNumber = CInt(_stepNum.Value),
            .Digits = CInt(_digitsNum.Value),
            .KeepOriginalName = _keepOriginalCheck.Checked,
            .FindText = _findText.Text, .ReplaceText = _replaceText.Text,
            .CaseSensitive = _caseCheck.Checked,
            .DateFormat = If(_dateFormatText.Text.Trim() = "",
                             "yyyyMMdd_HHmmss", _dateFormatText.Text.Trim()),
            .AutoNumberOnDuplicate = _autoNumberCheck.Checked,
            .TemplateText = If(_templateText.Text.Trim() = "",
                               "{parent}_{seq:001}", _templateText.Text.Trim())}
    End Function

    Protected Sub ApplyRule(rule As RenameRule)
        _loading = True
        _modeSequence.Checked = (rule.Mode = RenameMode.Sequence)
        _modeReplace.Checked = (rule.Mode = RenameMode.Replace)
        _modeDate.Checked = (rule.Mode = RenameMode.DateTime)
        _modeTemplate.Checked = (rule.Mode = RenameMode.Template)
        _prefixText.Text = rule.Prefix
        _suffixText.Text = rule.Suffix
        _startNum.Value = Math.Max(_startNum.Minimum,
                                   Math.Min(_startNum.Maximum, rule.StartNumber))
        _stepNum.Value = Math.Max(_stepNum.Minimum,
                                  Math.Min(_stepNum.Maximum, rule.StepNumber))
        _digitsNum.Value = Math.Max(_digitsNum.Minimum,
                                    Math.Min(_digitsNum.Maximum, rule.Digits))
        _keepOriginalCheck.Checked = rule.KeepOriginalName
        _findText.Text = rule.FindText
        _replaceText.Text = rule.ReplaceText
        _caseCheck.Checked = rule.CaseSensitive
        _dateFormatText.Text = rule.DateFormat
        _autoNumberCheck.Checked = rule.AutoNumberOnDuplicate
        _templateText.Text = If(String.IsNullOrEmpty(rule.TemplateText),
                                "{parent}_{seq:001}", rule.TemplateText)
        _loading = False
    End Sub

    Private Sub OnRuleChanged(sender As Object, e As EventArgs)
        If _loading Then Return
        RefreshPreview()
    End Sub

    ' ---------- ファイル収集とプレビュー ----------

    ''' <summary>対象フォルダ直下のファイル(無料版)。有料版で差し替え可能。</summary>
    Protected Overridable Function CollectFiles(folder As String) As List(Of String)
        If Not Directory.Exists(folder) Then Return New List(Of String)
        Return Directory.EnumerateFiles(folder).ToList()
    End Function

    ''' <summary>プレビュー生成(無料版ルール)。有料版で差し替え可能。</summary>
    Protected Overridable Function BuildPreviewItems(files As List(Of String)) As List(Of RenamePlanItem)
        Return RenameEngine.BuildPreview(files, CurrentRule())
    End Function

    Protected Sub RefreshFileList()
        Try
            If _droppedFiles IsNot Nothing Then
                _files = _droppedFiles.Where(Function(f) File.Exists(f)).ToList()
            Else
                Dim folder = _folderText.Text.Trim()
                _files = CollectFiles(folder)
            End If
        Catch ex As Exception
            _files = New List(Of String)
            SetStatus("ファイルを読み込めませんでした: " & ex.Message)
            _grid.Rows.Clear()
            Return
        End Try
        RefreshPreview()
    End Sub

    Protected Sub RefreshPreview()
        If _loading Then Return
        _plan = BuildPreviewItems(_files)
        _grid.Rows.Clear()
        For Each item In _plan
            Dim stateText = If(item.Status = PlanStatus.Ok, "変更可",
                               If(item.Status = PlanStatus.Unchanged, "変更なし", "エラー"))
            Dim memo = item.Message
            If item.Note <> "" Then memo &= If(memo = "", "", " / ") & item.Note
            Dim idx = _grid.Rows.Add(item.FolderPath, item.OldName, item.NewName,
                                     stateText, memo)
            Dim row = _grid.Rows(idx)
            If item.Status = PlanStatus.Error Then
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 225, 225)
            ElseIf item.Status = PlanStatus.Unchanged Then
                row.DefaultCellStyle.ForeColor = Color.Gray
            End If
        Next
        Dim ok = _plan.Where(Function(it) it.Status = PlanStatus.Ok).Count()
        Dim err = _plan.Where(Function(it) it.Status = PlanStatus.Error).Count()
        Dim same = _plan.Where(Function(it) it.Status = PlanStatus.Unchanged).Count()
        If _execButton IsNot Nothing Then
            _execButton.Enabled = (err = 0 AndAlso ok > 0)
        End If
        SetStatus($"対象{_plan.Count}件 / 変更可{ok}件 / 変更なし{same}件 / エラー{err}件" &
                  If(err > 0, "(エラーがあると実行できません)", ""))
    End Sub

    Protected Sub SetStatus(text As String)
        _statusLabel.Text = text
    End Sub

    ' ---------- 操作 ----------

    Private Sub OnPickFolder(sender As Object, e As EventArgs)
        Using dlg As New FolderBrowserDialog With {
            .Description = "リネーム対象のフォルダを選んでください"}
            If Directory.Exists(_folderText.Text.Trim()) Then
                dlg.SelectedPath = _folderText.Text.Trim()
            End If
            If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
            _droppedFiles = Nothing
            _folderText.Text = dlg.SelectedPath
            RefreshFileList()
        End Using
    End Sub

    Private Sub OnExecute(sender As Object, e As EventArgs)
        RefreshPreview()
        Dim ok = _plan.Where(Function(it) it.Status = PlanStatus.Ok).Count()
        Dim err = _plan.Where(Function(it) it.Status = PlanStatus.Error).Count()
        If err > 0 Then
            MessageBox.Show($"エラーが{err}件あります。プレビューのメモを確認して直してください。",
                            "リネーム実行", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        If ok = 0 Then
            MessageBox.Show("変更対象がありません。",
                            "リネーム実行", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim answer = MessageBox.Show(
            $"{ok}件のファイル名を変更します。よろしいですか?{vbLf}" &
            "(実行後も履歴から元に戻せます)",
            "リネーム実行", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If answer <> DialogResult.Yes Then Return

        Dim result = RenameEngine.Execute(_plan, _history)
        MessageBox.Show(result.Message, "リネーム実行",
                        MessageBoxButtons.OK,
                        If(result.Success, MessageBoxIcon.Information, MessageBoxIcon.Error))
        RefreshHistoryCombo()
        If _droppedFiles IsNot Nothing AndAlso result.Entry IsNot Nothing Then
            ' ドロップ指定の場合は新しいパスへ差し替えて表示を続ける
            Dim map = result.Entry.Items.ToDictionary(
                Function(it) it.OldPath, Function(it) it.NewPath,
                StringComparer.OrdinalIgnoreCase)
            _droppedFiles = _droppedFiles.Select(
                Function(f) If(map.ContainsKey(f), map(f), f)).ToList()
        End If
        RefreshFileList()
    End Sub

    Private Sub OnUndo(sender As Object, e As EventArgs)
        Dim entry = TryCast(_historyCombo.SelectedItem, HistoryEntry)
        If entry Is Nothing Then entry = _history.LatestUndoable()
        If entry Is Nothing Then
            MessageBox.Show("元に戻せる履歴がありません。",
                            "元に戻す", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim answer = MessageBox.Show(
            $"{entry.TimestampText} の実行({entry.Items.Count}件)を元の名前に戻します。よろしいですか?",
            "元に戻す", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If answer <> DialogResult.Yes Then Return

        Dim result = RenameEngine.Undo(entry, _history)
        MessageBox.Show(result.Message, "元に戻す",
                        MessageBoxButtons.OK,
                        If(result.Success, MessageBoxIcon.Information, MessageBoxIcon.Error))
        RefreshHistoryCombo()
        RefreshFileList()
    End Sub

    Protected Sub RefreshHistoryCombo()
        _historyCombo.Items.Clear()
        ' 新しい順に並べる
        For i As Integer = _history.Entries.Count - 1 To 0 Step -1
            _historyCombo.Items.Add(_history.Entries(i))
        Next
        If _historyCombo.Items.Count > 0 Then _historyCombo.SelectedIndex = 0
    End Sub

    ' ---------- ドラッグ&ドロップ / 終了 ----------

    Private Sub HandleDragEnter(sender As Object, e As DragEventArgs)
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            e.Effect = DragDropEffects.Copy
        End If
    End Sub

    Private Sub HandleDragDrop(sender As Object, e As DragEventArgs)
        Dim paths = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If paths Is Nothing OrElse paths.Length = 0 Then Return
        AcceptIntakePaths(paths.ToList())
    End Sub

    ''' <summary>「送る」メニューへの登録/解除(現在の実行ファイルを指す)。</summary>
    Protected Overridable ReadOnly Property SendToShortcutName As String
        Get
            Return "一括リネーム工房"
        End Get
    End Property

    Private Sub OnToggleSendTo(sender As Object, e As EventArgs)
        Try
            If PathIntake.IsSendToRegistered(SendToShortcutName) Then
                PathIntake.UnregisterSendTo(SendToShortcutName)
                SetStatus("エクスプローラーの「送る」から外しました。")
            Else
                Dim exePath = Environment.ProcessPath
                If String.IsNullOrEmpty(exePath) Then
                    exePath = Application.ExecutablePath
                End If
                PathIntake.RegisterSendTo(exePath, SendToShortcutName)
                SetStatus("エクスプローラーの「送る」に登録しました。" &
                          "ファイルを選んで「送る」から取り込めます。")
            End If
        Catch ex As Exception
            MessageBox.Show($"「送る」の登録/解除に失敗しました。{vbLf}{ex.Message}",
                            "送る", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Private Sub HandleFormClosing(sender As Object, e As FormClosingEventArgs)
        Try
            _settings.Rule = CurrentRule()
            If _droppedFiles Is Nothing Then
                _settings.LastFolder = _folderText.Text.Trim()
            End If
            SettingsStore.SaveSettings(_settings)
        Catch
            ' 設定保存の失敗で終了を妨げない
        End Try
    End Sub

End Class
