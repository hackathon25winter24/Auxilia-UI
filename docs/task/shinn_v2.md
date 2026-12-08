# shinn｜V2の盤面・攻撃コマンド・確定結果をつなぐ

**成果物**: 画面が選んだ攻撃を、その照準を作った盤面に対して一度だけ適用する通信経路。

miraが入力と描画を担当し、asparaのUseCaseが試合内キャラID、技、方向、対象を決める。Goの既存APIに意図を渡し、確定した盤面をSOに保存することで、画面がその通知で更新される。[全体設計](battle-attack-flow-design.md)・[Unity設計ガイド](unity-design-guide.md)

---

## 1. 編集範囲と引き渡すAPI

* **担当範囲**: [BattleConnector](../Assets/Scripts/Network/BattleConnector.cs)、新規の `Assets/Scripts/Network/BattleAttackAdapter.cs`、必要に応じた [BattleDataForOnline](../Assets/Scripts/ChangeableData_server/BattleDataForOnline.cs) の読み取り・通知部分と通信テスト。
  * SOアセットのInspectorやSceneを触る作業は mira に渡す。サーバーの既存 `ApplyAttack` と技定義を利用する。[通信リファレンス](battle-connector-reference.md)
* **引き渡すAPI**:
  * 型定義は aspara が所有。[共通契約表](aspara.md) に従い `IAttackGateway` を実装する。
  * miraには以下を渡す：
    * `BattleAttackAdapter(BattleConnector connector, string playerId)`
    * `ReadBoard()`（初期値読み取り）
    * `BoardChanged(AttackBoard)`（メインスレッド上の通知）
    * `PendingResolved(string matchId, AttackOutcome outcome)`
    * `Dispose()`（購読解除）
  * シーンをまたいで保留すべき送信記録は `BattleConnector` 側が所有し、アダプター再生成時にも同一試合の結果不明コマンドを照合できるようにする。再接続時に未解決のものがあれば、初期盤面に保留IDを添え、UseCaseの確定を抑止する契約を aspara と最初に共有する。

---

## 2. 実装手順

1. **受信内容を操作用に変換**
   * SOのStateから試合ID、`revision`、手番・phase、プレイヤー順、駒のID・所有者・HP・位置・形態をコピーする。
   * 試合認証に使う自分のIDはシーン初期化から受け取る。未受信時は準備待ちとして扱う。protobufの可変オブジェクトをUseCaseに渡さない。
2. **技定義を読む**
   * `GetDefinitions` のJSONを定義更新時に読み、`DefinitionId` で索引する。技名、基礎コスト、相対セルの `pattern` を同じ定義から取得する。
   * サーバーの `actor` と同じく `Wriggling || CombatStance` かつ代替定義ありなら `alternateAttacks` を選ぶ。定義未取得時は重複を抑えて取得し、到着時は盤面 `revision` が同じでも `BoardChanged` を通知する。
3. **照準時のrevisionで送る**
   * 現行 `SendAction` はロック取得後の最新 `revision` を採用している。攻撃用の新しい入口では、ロック取得後に `intent` の試合ID・`revision` と現在値を照合し、失効ならRPCを発行せず `Stale` を返す。
   * 有効なら照準時 `revision` を固定し、既存認証ヘッダーで `ApplyAttack` へ送る（キャラは試合内ID、技番号は0始まり、`target` は絶対座標、`direction` は単位ベクトル）。既存 `SendAttack` のシグネチャは維持する。
4. **同じ攻撃を識別**
   * 論理攻撃ごとに一意の `command ID` を生成し、要求と一緒に保持する。応答があいまいな通信再試行には同一ID・`revision`・payloadを使う。
   * サーバーからの明示拒否、送信前失効、適用確認、送信後の結果不明を区別して返す。現行実装で `null` にまとめている箇所では、原因が分かる段階で新しい入口用の結果を作る。
5. **盤面保存と解決通知**
   * RPC応答とストリームは既存 `StoreResponse` に集め、SO保存後に通知する。演出は既存の `sequence` による重複排除・欠落補完を通す。
   * 応答消失時は同一試合・`command ID` の確定記録、または同一要求の冪等再試行で解決する。他人の操作による `revision` 増加は成功の証拠にしない。
   * ストリームがRPCより先に着いた場合も含め、`Unknown` を返す処理と解決通知の間で結果を取りこぼさないようにする。確定イベントが既にあれば `Applied` として返す。
6. **寿命とエラー処理**
   * 送信前キャンセルと送信後の結果不明を区別する。シーン破棄後も、接続側は同じ試合について届いた確定盤面を保存できる。
   * 別試合の遅延応答は現在のSOへ反映しない。相手側の画面にも同じスナップショットが配信されるため、Connectorから直接 `ChangeView` を呼ぶ必要はない。

---

## 3. 並行作業と完了確認

* **契約共有前**: 既存のアクションロック、同一ID再試行、SOのイベント順序を確認し、ローカルDockerの試合で送信例を用意する。
* **契約共有後**: 固定の `AttackIntent` と受信順序を制御するテストで、画面なしで以下を確認する。

| 条件 | 合格の目安 |
|---|---|
| ロック待ちに `revision` が変化 | 新しい攻撃RPCは0件。`Stale` が返る |
| 正常な攻撃（応答とストリームがどちらの順でも到着） | 要求が指定した技・セル・向きと一致し、SOは最新値、同じ演出は1回 |
| 適用後に応答だけ消失 | 再試行のID・payloadが同一。HP・コストの変化は1回。別コマンドの成功を誤認しない |
| 状態は取得済みで定義が後着／別試合の古い応答が後着 | 前者は技一覧が更新され、後者は現在の盤面を上書きしない |

* **他メンバーへの引き渡し**:
  * **miraへ**: ローカル実行時の試合ID・`command ID`・期待 `revision`・対象座標・受信イベント順の確認例。
  * **asparaへ**: 拒否・失効・不明の各ケースを再現する条件。