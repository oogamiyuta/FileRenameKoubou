Imports System.IO
Imports System.Text

''' <summary>
''' 自動検証(無料版)。一時フォルダだけを使い、連番/置換/日付プレビュー、
''' 衝突検出、実行、履歴、元に戻す、異常系を機械検証する。
''' </summary>
Public Module SelfTestRunner

    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly _log As New StringBuilder()

    Public Function Run(outputDir As String) As Integer
        _passed = 0
        _failed = 0
        _log.Clear()
        Directory.CreateDirectory(outputDir)
        Dim work = Path.Combine(outputDir, "work")
        If Directory.Exists(work) Then Directory.Delete(work, True)
        Directory.CreateDirectory(work)

        TestSequence(work)
        TestReplace(work)
        TestDate(work)
        TestCollisions(work)
        TestInvalidNames()
        TestExecuteUndo(work, outputDir)
        TestSwapAndCaseOnly(work, outputDir)
        TestUndoConflict(work, outputDir)
        TestHistoryStore(outputDir)
        TestSettingsRoundTrip(outputDir)
        TestEditionGates()
        WriteSamples(outputDir)

        Dim summary = $"selftest: {_passed} passed, {_failed} failed"
        _log.AppendLine(summary)
        Console.WriteLine(_log.ToString())
        File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"),
                          _log.ToString(), New UTF8Encoding(False))
        Return If(_failed = 0, 0, 1)
    End Function

    Private Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _passed += 1
            _log.AppendLine($"PASS {name}")
        Else
            _failed += 1
            _log.AppendLine($"FAIL {name} {detail}")
        End If
    End Sub

    Private Sub CheckEqual(name As String, expected As String, actual As String)
        Check(name, String.Equals(expected, actual, StringComparison.Ordinal),
              $"(expected=[{expected}] actual=[{actual}])")
    End Sub

    Private Function MakeFiles(dir As String, ParamArray names As String()) As List(Of String)
        Directory.CreateDirectory(dir)
        Dim result As New List(Of String)
        For Each n In names
            Dim p = Path.Combine(dir, n)
            File.WriteAllText(p, "sample " & n, New UTF8Encoding(False))
            result.Add(p)
        Next
        Return result
    End Function

    ' ---------- 連番 ----------

    Private Sub TestSequence(work As String)
        Dim files = MakeFiles(Path.Combine(work, "seq"), "b.txt", "a.txt", "c.jpg")
        Dim rule As New RenameRule With {
            .Mode = RenameMode.Sequence, .Prefix = "写真_", .Suffix = "",
            .StartNumber = 1, .StepNumber = 1, .Digits = 3}
        Dim plan = RenameEngine.BuildPreview(files, rule)
        Check("連番 件数", plan.Count = 3)
        CheckEqual("連番 1件目(名前順)", "写真_001.txt", plan(0).NewName)
        CheckEqual("連番 2件目", "写真_002.txt", plan(1).NewName)
        CheckEqual("連番 拡張子保持", "写真_003.jpg", plan(2).NewName)
        Check("連番 全件変更可", plan.All(Function(it) it.Status = PlanStatus.Ok))
        Check("プレビューはファイルを変更しない",
              File.Exists(Path.Combine(work, "seq", "a.txt")))

        Dim rule2 As New RenameRule With {
            .Mode = RenameMode.Sequence, .Prefix = "IMG", .Suffix = "_x",
            .StartNumber = 10, .StepNumber = 5, .Digits = 4}
        Dim plan2 = RenameEngine.BuildPreview(files, rule2)
        CheckEqual("連番 開始/増分/桁数", "IMG0010_x.txt", plan2(0).NewName)
        CheckEqual("連番 増分2件目", "IMG0015_x.txt", plan2(1).NewName)

        Dim rule3 As New RenameRule With {
            .Mode = RenameMode.Sequence, .Prefix = "", .StartNumber = 1,
            .Digits = 2, .KeepOriginalName = True}
        Dim plan3 = RenameEngine.BuildPreview(files, rule3)
        CheckEqual("連番 元の名前を残す", "a_01.txt", plan3(0).NewName)

        Dim dup = RenameEngine.BuildPreview({files(0), files(0)}, rule)
        Check("重複入力は1件に絞る", dup.Count = 1)
    End Sub

    ' ---------- 置換 ----------

    Private Sub TestReplace(work As String)
        Dim files = MakeFiles(Path.Combine(work, "rep"),
                              "IMG_0001.jpg", "IMG_0002.jpg", "memo.txt")
        Dim rule As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "IMG", .ReplaceText = "旅行"}
        Dim plan = RenameEngine.BuildPreview(files, rule)
        Dim byOld = plan.ToDictionary(Function(it) it.OldName)
        CheckEqual("置換 基本", "旅行_0001.jpg", byOld("IMG_0001.jpg").NewName)
        Check("置換 対象なしは変更なし",
              byOld("memo.txt").Status = PlanStatus.Unchanged)

        Dim ruleCase As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "img",
            .ReplaceText = "X", .CaseSensitive = False}
        CheckEqual("置換 大文字小文字を区別しない", "X_0001.jpg",
                   RenameEngine.BuildPreview(files, ruleCase).
                       First(Function(it) it.OldName = "IMG_0001.jpg").NewName)

        Dim ruleCase2 As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "img",
            .ReplaceText = "X", .CaseSensitive = True}
        Check("置換 大文字小文字を区別する",
              RenameEngine.BuildPreview(files, ruleCase2).
                  First(Function(it) it.OldName = "IMG_0001.jpg").Status =
                  PlanStatus.Unchanged)

        Dim ruleExt As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "jpg", .ReplaceText = "png"}
        Check("置換 拡張子は対象外",
              RenameEngine.BuildPreview(files, ruleExt).
                  First(Function(it) it.OldName = "IMG_0001.jpg").Status =
                  PlanStatus.Unchanged)

        Dim ruleEmpty As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "", .ReplaceText = "X"}
        Check("置換 検索が空なら変更なし",
              RenameEngine.BuildPreview(files, ruleEmpty).
                  All(Function(it) it.Status = PlanStatus.Unchanged))
    End Sub

    ' ---------- 日付 ----------

    Private Sub TestDate(work As String)
        Dim dir = Path.Combine(work, "date")
        Dim files = MakeFiles(dir, "x.txt", "y.txt")
        Dim stamp = New DateTime(2026, 12, 15, 10, 30, 45)
        For Each f In files
            File.SetLastWriteTime(f, stamp)
        Next
        Dim rule As New RenameRule With {
            .Mode = RenameMode.DateTime, .Prefix = "撮影_",
            .DateFormat = "yyyyMMdd_HHmmss", .AutoNumberOnDuplicate = True}
        Dim plan = RenameEngine.BuildPreview(files, rule)
        CheckEqual("日付 書式", "撮影_20261215_103045.txt", plan(0).NewName)
        CheckEqual("日付 同名は連番で回避", "撮影_20261215_103045_002.txt", plan(1).NewName)
        Check("日付 連番回避後は全件変更可",
              plan.All(Function(it) it.Status = PlanStatus.Ok))

        Dim ruleNoAuto = rule.Clone()
        ruleNoAuto.AutoNumberOnDuplicate = False
        Dim plan2 = RenameEngine.BuildPreview(files, ruleNoAuto)
        Check("日付 連番回避なしは重複エラー",
              plan2.All(Function(it) it.Status = PlanStatus.Error))
    End Sub

    ' ---------- 衝突検出 ----------

    Private Sub TestCollisions(work As String)
        Dim dir = Path.Combine(work, "col")
        Dim files = MakeFiles(dir, "a.txt", "b.txt", "taken.txt")
        ' a,b を同じ名前へ -> 重複エラー。taken は対象外の既存ファイル
        Dim rule As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "a", .ReplaceText = "same"}
        Dim plan = RenameEngine.BuildPreview({files(0)}, rule)
        CheckEqual("衝突 単独置換は変更可", "same.txt", plan(0).NewName)

        Dim ruleDup As New RenameRule With {
            .Mode = RenameMode.Sequence, .Prefix = "same", .Digits = 0,
            .StartNumber = 1, .StepNumber = 0}
        Dim planDup = RenameEngine.BuildPreview({files(0), files(1)}, ruleDup)
        Check("衝突 変更後の重複を検出",
              planDup.All(Function(it) it.Status = PlanStatus.Error))

        Dim ruleTaken As New RenameRule With {
            .Mode = RenameMode.Replace, .FindText = "a", .ReplaceText = "taken"}
        Dim planTaken = RenameEngine.BuildPreview({files(0)}, ruleTaken)
        Check("衝突 既存ファイルとの衝突を検出",
              planTaken(0).Status = PlanStatus.Error)

        Dim missing = RenameEngine.BuildPreview(
            {Path.Combine(dir, "no-such-file.txt")},
            New RenameRule With {.Mode = RenameMode.Sequence, .Prefix = "x"})
        Check("衝突 元ファイルなしを検出",
              missing(0).Status = PlanStatus.Error)

        ' エラーがあると実行しない(ファイルがそのまま)
        Dim history = HistoryStore.Load(Path.Combine(work, "col-history.json"))
        Dim result = RenameEngine.Execute(planTaken, history)
        Check("実行 エラー時は実行しない", Not result.Success)
        Check("実行 エラー時は元ファイル無事", File.Exists(files(0)))
    End Sub

    Private Sub TestInvalidNames()
        Check("不正名 空", RenameEngine.CheckNewName("") <> "")
        Check("不正名 使えない文字", RenameEngine.CheckNewName("a/b.txt") <> "")
        Check("不正名 予約名", RenameEngine.CheckNewName("CON.txt") <> "")
        Check("不正名 末尾ピリオド", RenameEngine.CheckNewName("abc.") <> "")
        Check("不正名 長すぎ", RenameEngine.CheckNewName(New String("a"c, 256)) <> "")
        Check("正常名", RenameEngine.CheckNewName("旅行_001.jpg") = "")
    End Sub

    ' ---------- 実行と元に戻す ----------

    Private Sub TestExecuteUndo(work As String, outputDir As String)
        Dim dir = Path.Combine(work, "exec")
        Dim files = MakeFiles(dir, "one.txt", "two.txt")
        Dim historyPath = Path.Combine(outputDir, "test-history.json")
        If File.Exists(historyPath) Then File.Delete(historyPath)
        Dim history = HistoryStore.Load(historyPath)
        Dim rule As New RenameRule With {
            .Mode = RenameMode.Sequence, .Prefix = "文書_", .Digits = 2}
        Dim plan = RenameEngine.BuildPreview(files, rule)
        Dim result = RenameEngine.Execute(plan, history)
        Check("実行 成功", result.Success, result.Message)
        Check("実行 件数", result.RenamedCount = 2)
        Check("実行 新しい名前で存在",
              File.Exists(Path.Combine(dir, "文書_01.txt")) AndAlso
              File.Exists(Path.Combine(dir, "文書_02.txt")))
        Check("実行 古い名前は消える", Not File.Exists(Path.Combine(dir, "one.txt")))
        Check("履歴 記録される", history.Entries.Count = 1)
        Check("履歴 ファイルに保存", File.Exists(historyPath))

        Dim reloaded = HistoryStore.Load(historyPath)
        Check("履歴 読み直せる", reloaded.Entries.Count = 1 AndAlso
              reloaded.LatestUndoable() IsNot Nothing)

        Dim undo = RenameEngine.Undo(reloaded.LatestUndoable(), reloaded)
        Check("元に戻す 成功", undo.Success, undo.Message)
        Check("元に戻す 元の名前で存在",
              File.Exists(Path.Combine(dir, "one.txt")) AndAlso
              File.Exists(Path.Combine(dir, "two.txt")))
        Check("元に戻す 戻し済みになる", reloaded.LatestUndoable() Is Nothing)

        Dim undoAgain = RenameEngine.Undo(reloaded.Entries(0), reloaded)
        Check("元に戻す 二重実行は拒否", Not undoAgain.Success)

        Dim emptyPlan = RenameEngine.BuildPreview(
            files, New RenameRule With {.Mode = RenameMode.Replace,
                                        .FindText = "zzz", .ReplaceText = "q"})
        Check("実行 変更なしだけなら拒否",
              Not RenameEngine.Execute(emptyPlan, history).Success)
    End Sub

    Private Sub TestSwapAndCaseOnly(work As String, outputDir As String)
        Dim dir = Path.Combine(work, "swap")
        Dim files = MakeFiles(dir, "aaa.txt", "bbb.txt")
        ' aaa <-> bbb の入れ替え(手組みプレビューで検証)
        Dim plan As New List(Of RenamePlanItem) From {
            New RenamePlanItem With {.SourcePath = files(0), .NewName = "bbb.txt"},
            New RenamePlanItem With {.SourcePath = files(1), .NewName = "aaa.txt"}}
        RenameEngine.ValidatePlan(plan)
        Check("入れ替え 衝突扱いしない",
              plan.All(Function(it) it.Status = PlanStatus.Ok))
        Dim history = HistoryStore.Load(Path.Combine(outputDir, "test-history2.json"))
        Dim result = RenameEngine.Execute(plan, history)
        Check("入れ替え 実行成功", result.Success, result.Message)
        CheckEqual("入れ替え 中身も入れ替わる", "sample aaa.txt",
                   File.ReadAllText(Path.Combine(dir, "bbb.txt")).Trim())
        Dim undo = RenameEngine.Undo(result.Entry, history)
        Check("入れ替え 元に戻せる", undo.Success, undo.Message)
        CheckEqual("入れ替え 復元後の中身", "sample aaa.txt",
                   File.ReadAllText(Path.Combine(dir, "aaa.txt")).Trim())

        Dim dir2 = Path.Combine(work, "case")
        Dim files2 = MakeFiles(dir2, "photo.jpg")
        Dim plan2 As New List(Of RenamePlanItem) From {
            New RenamePlanItem With {.SourcePath = files2(0), .NewName = "Photo.jpg"}}
        RenameEngine.ValidatePlan(plan2)
        Check("大文字小文字だけの変更は変更可", plan2(0).Status = PlanStatus.Ok)
        Dim result2 = RenameEngine.Execute(plan2, history)
        Check("大文字小文字だけの変更を実行", result2.Success, result2.Message)
        Check("大文字小文字だけの変更が反映",
              Directory.GetFiles(dir2).Any(
                  Function(p) Path.GetFileName(p) = "Photo.jpg"))
    End Sub

    Private Sub TestUndoConflict(work As String, outputDir As String)
        Dim dir = Path.Combine(work, "undoconflict")
        Dim files = MakeFiles(dir, "orig.txt")
        Dim history = HistoryStore.Load(Path.Combine(outputDir, "test-history3.json"))
        Dim plan = RenameEngine.BuildPreview(
            files, New RenameRule With {.Mode = RenameMode.Sequence,
                                        .Prefix = "new", .Digits = 1})
        Dim result = RenameEngine.Execute(plan, history)
        Check("戻し衝突 準備の実行", result.Success, result.Message)
        ' 元の場所に別ファイルを作ると戻せない
        File.WriteAllText(Path.Combine(dir, "orig.txt"), "other")
        Dim undo = RenameEngine.Undo(result.Entry, history)
        Check("戻し衝突 拒否される", Not undo.Success)
        Check("戻し衝突 変更後ファイルは無事",
              File.Exists(Path.Combine(dir, "new1.txt")))
        File.Delete(Path.Combine(dir, "orig.txt"))
        Check("戻し衝突 解消後は戻せる",
              RenameEngine.Undo(result.Entry, history).Success)
    End Sub

    Private Sub TestHistoryStore(outputDir As String)
        Dim path = IO.Path.Combine(outputDir, "test-history-corrupt.json")
        File.WriteAllText(path, "{broken json")
        Dim store = HistoryStore.Load(path)
        Check("履歴 壊れていたら空で開始", store.Entries.Count = 0)
        Check("履歴 壊れたファイルは退避される",
              Directory.GetFiles(outputDir, "test-history-corrupt.json.corrupt-*").Length >= 1)
    End Sub

    Private Sub TestSettingsRoundTrip(outputDir As String)
        Dim path = IO.Path.Combine(outputDir, "test-settings.json")
        Dim settings As New AppSettings With {
            .LastFolder = "C:\sample",
            .Rule = New RenameRule With {
                .Mode = RenameMode.Replace, .FindText = "IMG",
                .ReplaceText = "旅行", .Digits = 4}}
        SettingsStore.SaveSettings(settings, path)
        Dim loaded = SettingsStore.LoadSettings(path)
        CheckEqual("設定 フォルダ往復", "C:\sample", loaded.LastFolder)
        CheckEqual("設定 ルール往復", "旅行", loaded.Rule.ReplaceText)
        Check("設定 モード往復", loaded.Rule.Mode = RenameMode.Replace)
    End Sub

    Private Sub TestEditionGates()
        Check("版 無料版である", Not EditionGate.IsPro AndAlso
              EditionGate.Current = Edition.Free)
        Check("版 無料機能が開いている",
              EditionGate.CanSequenceRename AndAlso EditionGate.CanReplaceRename AndAlso
              EditionGate.CanDateRename AndAlso EditionGate.CanUndo)
        Check("版 有料機能は閉じている",
              Not EditionGate.CanExifRename AndAlso Not EditionGate.CanRegexReplace AndAlso
              Not EditionGate.CanSaveRulePresets AndAlso
              Not EditionGate.CanProcessSubfolders)
    End Sub

    Private Sub WriteSamples(outputDir As String)
        Dim sb As New StringBuilder()
        sb.AppendLine("一括リネーム工房 サンプル(架空のファイル名)")
        sb.AppendLine("連番: IMG_0001.jpg -> 旅行_001.jpg")
        sb.AppendLine("置換: IMG_0001.jpg -> 旅行_0001.jpg (IMGを旅行へ置換)")
        sb.AppendLine("日付: photo.jpg -> 撮影_20261215_103045.jpg (更新日時)")
        File.WriteAllText(Path.Combine(outputDir, "sample-names.txt"),
                          sb.ToString(), New UTF8Encoding(False))
    End Sub

End Module
