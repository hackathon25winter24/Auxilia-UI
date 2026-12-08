# オンライン戦闘の攻撃操作設計

対象はルーム対戦から入る `BattleScene`。1ターン中の「自分の駒を選ぶ → 技を選ぶ → 十字キーで向ける → 対象マスを決める → 攻撃結果を見る」を最初の実装単位とする。

* 十字キーは画面上の上下左右への**向き指定**とする。
* 複数の候補から特定のマスを指定する操作は**盤面クリック／タップ**とする。

---

## 1. 現行の接続点

* **[BattleScene](../Assets/Scenes/GameScene/BattleScene.unity)**
  * 駒と技ボタンは `CharacterManager.OnButtonClick` 宛てに設定されている（技の引数は `Attack1` ～ `Attack3`）。
  * [BattleInputManager](../Assets/Scripts/BattlesV2/BattleInputManager.cs) は空で、シーンに直接配置されていない。移行時はシーンに入力先を配線し、同じボタンが旧処理と新処理の両方を発火しないことを確認する。
* **[BattleConnector](../Assets/Scripts/Network/BattleConnector.cs)** / **[BattleDataForOnline](../Assets/Scripts/ChangeableData_server/BattleDataForOnline.cs)** / **[ViewManager](../Assets/Scripts/BattlesV2/ViewManager.cs)**
  * 定義取得、攻撃送信、ストリーム受信、履歴の欠落補完がある。`BattleDataForOnline` が受信内容を保持し、`ViewManager` が `Changed → ChangeView(type)` で表示側に通知する。現状の攻撃ボタンから `SendAttack` への呼び出しは未接続。
* **[GridViewManager](../Assets/Scripts/BattlesV2/ViewManager/GridViewManager.cs)** / **[CharacterViewManager](../Assets/Scripts/BattlesV2/ViewManager/CharacterViewManager.cs)**
  * `GridViewManager` は描画時にSOの `uniqueGrids` を消費している。`CharacterViewManager` は初期配置が固定で、移動演出に同一フレームの `while` ループがある。攻撃による位置変更も表示できるよう、盤面を読み取り専用で描画し、演出をフレーム間で進める必要がある。

---

## 2. 依存方向と状態の所有者

[設計ガイド](unity-design-guide.md)に従い、Unityの具体的な入力・描画と、攻撃操作の進行を分離する（以下の新しい型名は実装案）。

| 配置・担当 | 所有する状態と仕事 | 呼び出し先 |
|---|---|---|
| **Presentation / BattleInputManager** | 画面の駒、技ボタン、盤面、十字キー、決定・取消を操作に翻訳。キーボードと画面ボタンは同じ入口を使う | `AttackUseCase` |
| **Application / AttackUseCase**（Pure C#） | シーン内の一時状態（選択中の駒の試合内ID、技番号、向き、対象、照準を作った試合ID・revision、送信中フラグ）を所有 | `AttackPattern`、`IAttackGateway` |
| **Domain / AttackPattern**（Pure C#） | 技の相対座標、駒の座標、向き、盤面サイズからプレビュー用セルを返す純粋関数 | 整数のセル・方向のみ |
| **Infrastructure / 既存Connector接続アダプター** | SOと技定義JSONを読み、操作に必要な値をC#の読み取り専用データに写す。Applicationに置く送信契約 `IAttackGateway` を実装 | `BattleConnector`、`BattleDataForOnline` |
| **Presentation / Presenter・既存View** | ローカル操作変更で範囲・カーソル・ボタンを更新。受信SOの変更で駒・HP・コスト・地形の表示と演出を更新 | `GridViewManager`、`CharacterViewManager`、既存 `ViewManager` |
| **Go / 既存の戦闘ドメイン** | ターン、コスト、対象条件を検証し、ダメージ、回復、特殊効果、勝敗を確定する | 永続化とSnapshot配信は既存経路 |

### 設計上の制約
* `AttackUseCase` は `MonoBehaviour`、protobuf、SO、具体的なViewを参照しない。シーン初期化時に外側で組み立てる。
* 通信担当の責務は受信SOへの保存と変更通知まで。ローカルの照準変更はPresenterに通知し、確定済み盤面の変更イベントと区別する。
* 初回表示は現在のSOを一度読む。購読はシーン有効期間に限り、破棄時は選択状態と入力購読を解除する。試合ストリームの寿命は既存Connectorが管理する。

---

## 3. 入力から結果までのフロー

1. **駒を選ぶ**
   * 読み取り側は試合ID、`revision`、手番、phase、所有者、HP、座標を渡す。
   * 開始済み・未終了、自分の手番、操作可能なphase、自分の生存駒を条件に技一覧を開く。観戦者・相手の手番は盤面の受信と表示を続ける。
   * クリックした駒は描画時に紐付けた試合内 `Character.Id` で識別する（画像番号やキャラ定義IDは送信に使わない）。
2. **技を選ぶ**
   * `Attack1/2/3` を境界で `0/1/2` へ変換する。
   * 取得済みの `GetDefinitions` を `DefinitionId` で引き、サーバーの `actor` と同じく `Wriggling || CombatStance` かつ代替定義ありなら `alternateAttacks`、それ以外は `attacks` を読む。技名・基礎コスト・`pattern` は同じ定義から取る。定義未取得時は確定を無効にして再取得する。
3. **範囲を表示する**
   * 1Pの初期方向はサーバー座標の右、2Pは左。攻撃者座標を原点に、各相対セルを回転・平行移動して盤外を除く（盤面は現行8×5）。
   * 範囲・選択マスは盤面上の独立した表示レイヤーに描き、確定済みの地形を保持する。色付きセルは技の幾何学的な範囲を示し、命中・実際の効果対象はサーバーが決める。
4. **十字キーで向きを変更する**
   * 押した画面方向をサーバーの単位ベクトルに変換して全セルを再計算する（現行グリッドのYは下向き）。
   * 2Pを左右反転表示する場合は、セルのXを `幅−1−x`、方向のXを `−dx` とする相互変換を描画・入力で共有する。向き変更だけではRPCを送らない。
5. **対象を指定する**
   * 範囲内のセルをクリックすると対象カーソルが移る。候補が1マスなら自動選択、複数なら明示選択を基本にする。
   * 向き変更後も範囲に残る対象は維持し、範囲外になったら選び直す。空範囲・対象未選択では確定を無効にする。
   * 設置技では指定セルが設置先。通常の範囲攻撃でもAPIは範囲内の `target` を要求し、実際には範囲内の複数対象へ作用し得る。
6. **攻撃を確定する**
   * 照準時と現在の試合・`revision`・操作条件を照合し、送信中へ遷移して二重入力を止める。
   * 送る値は試合内キャラID、技番号、対象の絶対セル、向き。アダプターから既存の `BattleServiceV2.ApplyAttack` に接続し、Connectorが認証情報・`command ID` を付ける。ダメージ・命中リスト・消費後のコストはGoが算出する。
7. **受信結果を反映する**
   * RPC応答とストリームの双方を既存の `StoreResponse → StoreSnapshot → NotifyChanged` に通す。
   * 盤面の最終値をSOから読み、`ChangeView(type)` の `SKILL_USED`、`DAMAGED`、`HEALED`、`TILE_ADDED`、`COST_CHANGED` 等で演出する。同じイベントを応答ハンドラーから再生しない。
   * 複数イベントを後で演出する場合は通知中に `CurrentEvent` を複製して順に再生する。再接続時や演出が欠けた場合にも最新盤面を丸ごと描画できるようにする。

### プレビューの計算例
サーバー座標で駒が $(3, 2)$、技の相対セルが $(1, 0), (2, 0)$ の場合：
* 右向き $(1, 0)$ → $(4, 2), (5, 2)$
* 上向き $(0, -1)$ → $(3, 1), (3, 0)$

計算式はオフセット $(u, v)$、向き $(dx, dy)$ に対して以下（Goの `attackCells` と同じ規約）：
$$(x + u \cdot dx - v \cdot dy,\; y + u \cdot dy + v \cdot dx)$$

---

## 4. 競合・取消・通信失敗時の挙動

| 状況 | 次の状態 |
|---|---|
| **技変更・取消** | プレビューを差し替える、または消して駒選択へ戻る。送信は発生しない |
| **照準中に新しいrevision** | 最新位置・技定義で照準を再構築。手番終了・形態変更・駒消滅など選択の前提が崩れたら選択を解除。古い照準では確定できない |
| **送信待ち中に盤面更新** | Connector内のロック取得後にも照準時の試合ID・`revision` を照合。異なれば送信を取りやめて再表示。現行 `SendAction` はロック後の最新 `revision` を採用するため、攻撃用オーバーロードで照準時の値を渡し、RPCにもその `revision` を載せる |
| **成功／拒否** | 成功はプレビューを閉じ、SOの確定値を表示。拒否は再同期後に操作条件を再評価し、理由を表示。入力可否は最新盤面と送信中フラグから決める |
| **タイムアウト・切断** | 応答より先にストリームで適用結果が届く場合がある。既存の通信再試行は同じ `command ID` を使用。結果不明時に新規IDで自動再送しない。確定結果を確認できるまで再入力を止める |

> 現行 `SendAttack` の戻り値はSnapshotまたは `null`。実装時は既存シグネチャを維持し、上記オーバーロードから少なくとも「適用済み／拒否・照準失効／結果不明」と `command ID` を返す。結果不明時は同一IDの確定イベント・履歴または同一要求の冪等再試行で照合する。単なる `revision` 増加は当該攻撃の成功とみなさない。

---

## 5. 実装順と受け入れ確認

1. **入力とプレビュー**: 通常シーンの既存ボタン・駒を接続し、十字キーで4方向、取消、複数候補の選択を通す。非対称パターン、盤端、代替形態、2P反転をGoの `attackCells` と共通の期待座標で検証する。
2. **通信**: 選んだ対象と表示範囲を照合し、確定の連打で論理コマンドが1件であること、相手ターン・古い `revision` の送信が通らないことを確認する。
3. **描画と演出**: 固定初期配置をSOからの生成へ切り替え、駒をインスタンスIDで更新する。HP、コスト、地形、押し出し、撃破を攻撃前後で比較する。入力・演出中もUnityのメインスレッドが次フレームへ進むことを確認する。
4. **通し確認**: ローカルDockerに2人で接続し、各視点で攻撃範囲を回し、同じ確定座標・HP・コストになること、応答とストリームの順が入れ替わっても演出が1回であること、再接続・シーン再入場時に購読が重複しないことを確認する。

---

## 参照
* サーバー側の照合元: [ApplyAttack・attackCells](../../Auxilia/domain/gamev2/gameV2.go) / [技定義](../../Auxilia/domain/gamev2/charactersV2.go)
* 通信契約の詳細: [BattleConnectorリファレンス](battle-connector-reference.md)