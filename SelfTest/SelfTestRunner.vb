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
        TestIntake(work, outputDir)
        TestTemplate(work)
        TestJournalRecovery(work, outputDir)
        TestInvalidNamesExtra()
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
              EditionGate.CanDateRename AndAlso EditionGate.CanUndo AndAlso
              EditionGate.CanTemplateRename AndAlso EditionGate.CanSendToIntake)
        Check("版 有料機能は閉じている",
              Not EditionGate.CanExifRename AndAlso Not EditionGate.CanRegexReplace AndAlso
              Not EditionGate.CanSaveRulePresets AndAlso
              Not EditionGate.CanProcessSubfolders)
    End Sub

    ' ---------- 取り込み(ドロップ/送る/引数) ----------

    Private Sub TestIntake(work As String, outputDir As String)
        Dim dir = Path.Combine(work, "intake")
        Dim files = MakeFiles(dir, "a.txt", "b.txt")
        Directory.CreateDirectory(Path.Combine(dir, "sub"))
        File.WriteAllText(Path.Combine(dir, "sub", "c.txt"), "x")
        Dim other = MakeFiles(Path.Combine(work, "intake2"), "d.txt")

        Dim parsed = PathIntake.ParseLaunchArgs(
            {"--selftest", "out", files(0), "--unknown", other(0)})
        Check("取込 引数解析はオプションを除く",
              parsed.Count = 2 AndAlso parsed(0) = files(0))

        Dim expanded = PathIntake.ExpandIntake({dir, other(0), files(0),
                                                Path.Combine(dir, "missing.txt")})
        Check("取込 フォルダ展開+重複除去+存在しないもの除外",
              expanded.Count = 3, $"(count={expanded.Count})")
        Dim recursive = PathIntake.ExpandIntake({dir}, recursive:=True)
        Check("取込 再帰展開はサブフォルダも含む", recursive.Count = 3)

        Dim merged = PathIntake.MergePaths({files(0)}, {files(0), files(1)})
        Check("取込 合流は重複しない", merged.Count = 2)

        ' 「送る」登録は一時フォルダを送り先にして検証(実SendToは触らない)
        Dim sendToDir = Path.Combine(outputDir, "sendto")
        Directory.CreateDirectory(sendToDir)
        Check("送る 未登録", Not PathIntake.IsSendToRegistered("テスト工房", sendToDir))
        PathIntake.RegisterSendTo(
            Path.Combine(dir, "a.txt"), "テスト工房", sendToDir)
        Check("送る 登録でショートカットができる",
              PathIntake.IsSendToRegistered("テスト工房", sendToDir) AndAlso
              File.Exists(PathIntake.SendToShortcutPath("テスト工房", sendToDir)))
        Check("送る 解除できる",
              PathIntake.UnregisterSendTo("テスト工房", sendToDir) AndAlso
              Not PathIntake.IsSendToRegistered("テスト工房", sendToDir))
        Check("送る 無いものの解除はFalse",
              Not PathIntake.UnregisterSendTo("テスト工房", sendToDir))
    End Sub

    ' ---------- テンプレート ----------

    Private Sub TestTemplate(work As String)
        Dim dir = Path.Combine(work, "tpl", "旅行")
        Dim files = MakeFiles(dir, "IMG_1.jpg", "IMG_2.jpg")
        File.SetLastWriteTime(files(0), New DateTime(2026, 12, 15, 10, 30, 45))
        File.SetLastWriteTime(files(1), New DateTime(2026, 12, 16, 9, 0, 0))
        Dim rule As New RenameRule With {
            .Mode = RenameMode.Template,
            .TemplateText = "{parent}_{modified:yyyyMMdd}_{seq:001}",
            .StartNumber = 1, .StepNumber = 1}
        Dim plan = RenameEngine.BuildPreview(files, rule)
        CheckEqual("テンプレート parent+modified+seq",
                   "旅行_20261215_001.jpg", plan(0).NewName)
        CheckEqual("テンプレート 2件目", "旅行_20261216_002.jpg", plan(1).NewName)
        Check("テンプレート 全件変更可",
              plan.All(Function(it) it.Status = PlanStatus.Ok))

        Dim ruleName As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "{name}_{ext}_{seq:3}"}
        CheckEqual("テンプレート name+ext+seq桁数", "IMG_1_jpg_001.jpg",
                   RenameEngine.BuildPreview(files, ruleName)(0).NewName)

        Dim ruleCreated As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "{created:yyyy}_{seq}"}
        Dim createdPlan = RenameEngine.BuildPreview({files(0)}, ruleCreated)
        Check("テンプレート createdが展開される",
              createdPlan(0).NewName.EndsWith("_001.jpg") AndAlso
              createdPlan(0).Status = PlanStatus.Ok, createdPlan(0).NewName)

        Dim ruleBad As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "{unknown}_{seq}"}
        Dim badPlan = RenameEngine.BuildPreview(files, ruleBad)
        Check("テンプレート 未知の置換子はエラー",
              badPlan.All(Function(it) it.Status = PlanStatus.Error))
        Check("テンプレート 未知時は実行しない",
              Not RenameEngine.Execute(badPlan, Nothing).Success AndAlso
              File.Exists(files(0)))

        Dim ruleUnclosed As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "{seq"}
        Check("テンプレート 閉じ忘れはエラー",
              RenameEngine.BuildPreview(files, ruleUnclosed).
                  All(Function(it) it.Status = PlanStatus.Error))

        Dim ruleBrace As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "{{seq}}_{seq:01}"}
        CheckEqual("テンプレート 波括弧エスケープ", "{seq}_01.jpg",
                   RenameEngine.BuildPreview({files(0)}, ruleBrace)(0).NewName)

        ' テンプレート結果が予約名・禁止文字になればプレビューで止まる
        Dim ruleReserved As New RenameRule With {
            .Mode = RenameMode.Template, .TemplateText = "CON"}
        Check("テンプレート 予約名はエラー",
              RenameEngine.BuildPreview({files(0)}, ruleReserved)(0).Status =
              PlanStatus.Error)
    End Sub

    ' ---------- 途中失敗ジャーナルと復旧 ----------

    Private Sub TestJournalRecovery(work As String, outputDir As String)
        ' 実行中(executing)のまま落ちた想定: 1件は一時名、1件は新名、1件は旧名
        Dim dir = Path.Combine(work, "journal")
        Directory.CreateDirectory(dir)
        Dim oldA = Path.Combine(dir, "a.txt")
        Dim newA = Path.Combine(dir, "new-a.txt")
        Dim tempA = Path.Combine(dir, ".frk-tmp-aaa.txt")
        Dim oldB = Path.Combine(dir, "b.txt")
        Dim newB = Path.Combine(dir, "new-b.txt")
        Dim oldC = Path.Combine(dir, "c.txt")
        Dim newC = Path.Combine(dir, "new-c.txt")
        File.WriteAllText(tempA, "A")
        File.WriteAllText(newB, "B")
        File.WriteAllText(oldC, "C")

        Dim historyPath = Path.Combine(outputDir, "test-journal.json")
        If File.Exists(historyPath) Then File.Delete(historyPath)
        Dim history = HistoryStore.Load(historyPath)
        Dim entry As New HistoryEntry With {
            .TimestampText = "2026-12-16 00:00:00", .State = "executing"}
        entry.Items.Add(New HistoryItem With {
            .OldPath = oldA, .NewPath = newA, .TempPath = tempA})
        entry.Items.Add(New HistoryItem With {
            .OldPath = oldB, .NewPath = newB,
            .TempPath = Path.Combine(dir, ".frk-tmp-bbb.txt")})
        entry.Items.Add(New HistoryItem With {
            .OldPath = oldC, .NewPath = newC,
            .TempPath = Path.Combine(dir, ".frk-tmp-ccc.txt")})
        history.Add(entry)

        ' 再起動想定: 読み直して復旧対象として見つかり、元に戻せる
        Dim reloaded = HistoryStore.Load(historyPath)
        Check("ジャーナル 実行中履歴が復旧対象になる",
              reloaded.RecoverableEntries().Count = 1)
        Check("ジャーナル 一時名も保存される",
              reloaded.Entries(0).Items(0).TempPath = tempA)
        Dim undo = RenameEngine.Undo(reloaded.RecoverableEntries()(0), reloaded)
        Check("ジャーナル 途中失敗から元に戻せる", undo.Success, undo.Message)
        Check("ジャーナル 全件旧名に戻る",
              File.ReadAllText(oldA).Trim() = "A" AndAlso
              File.ReadAllText(oldB).Trim() = "B" AndAlso
              File.ReadAllText(oldC).Trim() = "C")
        Check("ジャーナル 戻した後は復旧対象でない",
              HistoryStore.Load(historyPath).RecoverableEntries().Count = 0)

        ' 実行は移動前に履歴へ書く: 成功後は completed で一時名付き
        Dim dir2 = Path.Combine(work, "journal2")
        Dim files = MakeFiles(dir2, "one.txt")
        Dim history2 = HistoryStore.Load(
            Path.Combine(outputDir, "test-journal2.json"))
        Dim plan = RenameEngine.BuildPreview(
            files, New RenameRule With {.Mode = RenameMode.Sequence,
                                        .Prefix = "done", .Digits = 1})
        Dim result = RenameEngine.Execute(plan, history2)
        Check("ジャーナル 実行成功でcompleted",
              result.Success AndAlso result.Entry.State = "completed")
        Check("ジャーナル 一時名が記録される",
              result.Entry.Items(0).TempPath.Contains(".frk-tmp-"))

        ' プレビュー後に同名ファイルが現れたら、実行直前の再検証で止まる
        Dim dir3 = Path.Combine(work, "stale")
        Dim files3 = MakeFiles(dir3, "x.txt")
        Dim plan3 = RenameEngine.BuildPreview(
            files3, New RenameRule With {.Mode = RenameMode.Replace,
                                         .FindText = "x", .ReplaceText = "y"})
        Check("再検証 プレビュー時点は変更可", plan3(0).Status = PlanStatus.Ok)
        File.WriteAllText(Path.Combine(dir3, "y.txt"), "blocker")
        Dim stale = RenameEngine.Execute(plan3, Nothing)
        Check("再検証 実行直前に衝突を検出して止まる",
              Not stale.Success AndAlso File.Exists(files3(0)) AndAlso
              File.ReadAllText(Path.Combine(dir3, "y.txt")).Trim() = "blocker")
    End Sub

    Private Sub TestInvalidNamesExtra()
        Check("不正名 予約名+空白", RenameEngine.CheckNewName("con .txt") <> "")
        Check("不正名 COM0", RenameEngine.CheckNewName("COM0.txt") <> "")
        Check("不正名 CLOCK$", RenameEngine.CheckNewName("CLOCK$.txt") <> "")
        Check("不正名 先頭空白", RenameEngine.CheckNewName(" abc.txt") <> "")
        Check("不正名 拡張子前の末尾ピリオド",
              RenameEngine.CheckNewName("abc..txt") <> "")
        Check("不正名 制御文字",
              RenameEngine.CheckNewName("a" & ChrW(1) & "b.txt") <> "")
        Check("正常名 予約名に似た名前", RenameEngine.CheckNewName("console.txt") = "")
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
