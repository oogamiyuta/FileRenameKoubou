' 無料版/有料版の出し分け(無料版ビルド)。
' 無料版: 連番・置換・日付(更新日時)ルール、変更前/後プレビュー、
' 衝突検出、履歴から元に戻す。
' 有料版(BOOTHで販売予定): 撮影日時/EXIF命名、正規表現置換、
' ルール保存(プリセット)、サブフォルダ一括処理。
' 有料版の実装はこのリポジトリには含まれず、無料版では案内表示のみ行う。
' 版はビルドで固定され、実行時の切替はない。

Public Enum Edition
    Free = 0
    Pro = 1
End Enum

Public Module EditionGate

    Public ReadOnly Property Current As Edition
        Get
            Return Edition.Free
        End Get
    End Property

    Public ReadOnly Property IsPro As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property DisplayName As String
        Get
            Return "無料版"
        End Get
    End Property

    ' --- 無料版で使えるもの ---
    Public ReadOnly Property CanSequenceRename As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanReplaceRename As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanDateRename As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanTemplateRename As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanSendToIntake As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanUndo As Boolean
        Get
            Return True
        End Get
    End Property

    ' --- 有料版のみ(無料版では案内表示だけ) ---
    Public ReadOnly Property CanExifRename As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanRegexReplace As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanSaveRulePresets As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanProcessSubfolders As Boolean
        Get
            Return False
        End Get
    End Property

End Module
