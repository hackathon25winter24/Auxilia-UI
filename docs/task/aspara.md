# aspara｜攻撃の選択・照準・確定ロジックの実装仕様

**成果物**: Unityを起動せずに「この駒のこの技を上に向け、このマスに確定する」までを検証・実行できるPure C#コード一式（`Application` / `Domain` 層および単体テスト）。

mira（UI・入力）と shinn（通信・SO保存）の間で、**「何が選択されていて、何を表示でき、いつ送信できるか」**のルールと状態を管理する。攻撃結果の確定はGoサーバー、SOへの保存はshinn、画面表示はmiraが担当する。

---

## 1. 配置と編集範囲

* **Application層（UseCase・契約）**: `Assets/Scripts/BattlesV2/Attack/Application/`
* **Domain層（幾何計算・純粋関数）**: `Assets/Scripts/BattlesV2/Attack/Domain/`
* **担当範囲**: 上記ディレクトリの契約型・UseCase・純粋関数、およびそれらの単体テスト。
* **制約**: これらの型に **Unity（`MonoBehaviour`, `ScriptableObject` 等）、gRPC、protobuf の型を一切含めない**。

---

## 2. 最初に共有する共通契約（インターフェース・型）

最初の小さな変更で、以下の公開型とメソッド宣言をmira・shinnへ共有する。列挙値やメソッド名を変更する場合は、利用側（mira / shinn）と同じ変更で揃える。

### 境界ごとの契約

| 境界 | 契約（型・メソッド） | 役割・備考 |
|---|---|---|
| **mira → UseCase** | `AttackUseCase(IAttackGateway gateway)`<br>・`SelectActor(string characterId)`<br>・`SelectSkill(int index)`<br>・`SetFacing(Cell unit)`<br>・`SelectTarget(Cell cell)`<br>・`Cancel()`<br>・`Task ConfirmAsync(CancellationToken ct)` | セル・方向はすべて**サーバー座標**で受け取る。 |
| **UseCase → mira** | `AttackPreview Current { get; }`<br>`event Action<AttackPreview> PreviewChanged;` | 読み取り専用で公開。操作段階、選択駒、表示用技一覧（番号・名前・基礎コスト）、選択技、向き、候補セル、対象セル（未選択可）、確定可否、待機・拒否理由を含む。 |
| **shinn → UseCase** | `UpdateBoard(AttackBoard board)` | 試合ID、`ulong` の `revision`、盤面幅・高さ、自分のID、両プレイヤーのIDと順、手番・phase・開始／終了、定義の利用可否、駒一覧、任意の `PendingCommandId` を含む。 |
| **UseCase → shinn** | `IAttackGateway.SubmitAsync(AttackIntent intent, CancellationToken ct)`<br>→ `Task<AttackOutcome>` | `intent`: 試合ID、照準時 `revision`、駒ID、0始まりの技番号、対象セル、方向。<br>`outcome`: 結果（`Applied` / `Rejected` / `Stale` / `Unknown`）、コマンドID（送信前失効なら空可）、表示用理由。 |
| **結果不明からの復帰** | `ResolvePending(string matchId, AttackOutcome outcome)` | shinnのアダプターが後から確定できた場合、miraのシーン配線経由で呼び出す。**同じ試合・同じコマンドIDの結果のみ**を受理する。 |

### データ型の設計ルール

* **`Cell`**: 整数 `X`・`Y` を持つ値型（`struct` または `record struct`）。
* **`AttackBoard`**: 駒情報（試合内ID、所有者、定義ID、HP、座標、形態、現在の形態に対応した技一覧と各技の相対セル列）および `PendingCommandId`（未解決コマンドがある場合）を保持する。
* **不変性・カプセル化**: 公開コレクションはスナップショット（または読み取り専用）として渡し、呼び出し先から内容を書き換えられないようにする。シーン再入場時に `PendingCommandId` があれば結果待ち状態から再開する。

---

## 3. 実装ステップと仕様

### ステップ1：駒選択
* 初期状態は「未選択」。
* **選択可能条件**: 試合が開始済み・未終了、かつ自分の操作可能な手番（phase）であり、対象が自分の生存駒であること。条件を満たせば技選択へ進む。
* **閲覧・待機**: 観戦者・相手ターン・ターン終了処理中でも盤面の閲覧は可能。技定義の到着待ちの間は待機理由を表示し、確定を無効にする。

### ステップ2：範囲計算（`AttackPattern`）
* `AttackPattern` に「駒の位置 $(x, y)$」「技の相対セル列」「4方向の単位ベクトル $(dx, dy)$」「盤面サイズ（幅・高さ）」を渡す。
* 相対座標 $(u, v)$ を以下の式で回転・平行移動し、盤外を除外する：
  $$(x + u \cdot dx - v \cdot dy,\; y + u \cdot dy + v \cdot dx)$$
* **初期方向**: 1Pは `(+1, 0)`、2Pは `(-1, 0)`。
* **注意**: Domain/Application層では画面表示用の左右反転を行わない（表示・入力の反転変換はmira側が担当する）。

### ステップ3：対象選択
* 技を変更したら、以前の対象選択は解除する。
* 方向を変更しても、現在の対象セルが新しい範囲内に残っていれば維持する。
* 候補セルの個数に応じた挙動：
  * **1つ**: 自動選択
  * **複数**: クリック待ち（未選択状態）
  * **空**: 確定不可
* **責務の境界**: プレビューはあくまで幾何学的な候補を示す。HP増減や命中結果を予測して確定盤面を書き換える責務はサーバーにある。

### ステップ4：新しい盤面（`UpdateBoard`）の反映
* 同一試合で古い `revision` は破棄する。
* 同じ `revision` であっても、技定義の到着によって操作可能になるケースがあるため更新を受け入れる。
* 新しい `revision` を受け取ったら選択条件を再評価する：
  * 駒の消滅・手番交代・形態変更 → **照準を解除**
  * 駒の位置変更 → **範囲を再計算し、最新の内容で再確定させる**

### ステップ5：送信（`ConfirmAsync`）と状態遷移
* 確定入力を受けた時点で `AttackIntent` を固定し、`await` 前に「送信中」状態へ遷移させる。連打や取消操作による二重送信を防止する。
* 応答結果に応じた遷移：
  * **`Applied`（成功）**: 照準を閉じる。
  * **`Rejected` / `Stale`（拒否・失効）**: 最新盤面で選び直す（理由を表示）。
  * **`Unknown`（結果不明）**: 同一コマンドが解決される（`ResolvePending`）まで確定操作を止める。
* **非同期処理の注意点**:
  * 送信中に届いた盤面更新は保持し、送信中フラグを勝手に解除しない。
  * シーン破棄後に返ってきた応答は、新しい試合に適用しない。

---

## 4. 単独での完了確認（単体テスト）

偽の `IAttackGateway` に送信記録を残す形で、Unityを起動せずに以下を検証する。

### 基本経路（合格基準）
* 駒 `(3, 2)`、相対セル `(1, 0), (2, 0)` の技を**上**（サーバー座標で `(0, -1)`）に向ける。
* 候補セルが `(3, 1), (3, 0)` になること。
* 十字キー操作（向き変更）の段階で送信件数が **0件** であること。
* `(3, 0)` を選んで確定を連打しても、送信件数が **1件** であること。

### エッジケースの確認項目
* 盤端での範囲クリップ（盤外除外）
* 非対称技の4方向回転
* 観戦者視点での操作制限
* 形態変更による照準解除
* 同一 `revision` での技定義の後着
* 送信中の手番交代
* 別コマンドの解決通知（`ResolvePending`）の無視

---

## 5. 他メンバーへの引き渡し事項

* **miraへ**: 入力例と `AttackPreview` の状態遷移パターン
* **shinnへ**: 送信 `AttackIntent` のサンプルと、4種類の結果（`Applied / Rejected / Stale / Unknown`）および `ResolvePending` の扱い