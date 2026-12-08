# mira｜BattleSceneの入力・プレビュー・結果表示をつなぐ

**成果物**: プレイヤーが実際に操作する `BattleScene`。駒と技を選び、十字キーで範囲を向け、盤面をタップして確定できるようにする。

照準の状態と範囲計算は aspara、V2との通信とSOへの保存は shinn が担当する。画面では、ローカルの照準と両プレイヤーに配信された確定盤面をそれぞれのタイミングで描画する。[全体設計](battle-attack-flow-design.md)・[Unity設計ガイド](unity-design-guide.md)

---

## 1. 編集範囲と接続先

* **担当範囲**: `BattleScene` と、このシーンで必要となるUIプレハブ・Inspector設定・表示スクリプト。
  * 主な対象: [BattleInputManager](../Assets/Scripts/BattlesV2/BattleInputManager.cs)、[ViewManager](../Assets/Scripts/BattlesV2/ViewManager.cs) とその子View、およびシーン初期化コード。
  * 既存のアイコン、ボタン、効果音、技ウィンドウを使い、攻撃に関係するイベント配線を差し替える。Unityで追加したアセットの `.meta` も一緒に渡す。
* **外部との接続**:
  * 境界の型とメソッドは [asparaの共通契約表](aspara.md) を参照。
  * 画面は `AttackUseCase` の入力メソッドを呼び、`Current` / `PreviewChanged` を表示に使う。
  * shinnの `BattleAttackAdapter` を既存の `BattleConnector`・ログイン中の自分のIDで生成し、Gatewayとして `AttackUseCase` に注入する。
  * アダプターの `BoardChanged → UpdateBoard` と `PendingResolved → ResolvePending` をシーンで接続する。
  * アプリ全体で共有する通信の寿命と、シーン内の入力購読の寿命を分離する。

---

## 2. プレイヤーの操作順に沿った実装手順

1. **画面を開く**
   * 現在の `BattleDataForOnline` と接続し、各通知の購読後にアダプターの初期盤面とUseCaseの `Current` を描画する。
   * 駒はサーバーの試合内IDをキーに生成・更新し、自分・相手・観戦者で同じ駒を識別できるようにする（現在の固定配置はオンライン対戦では受信配置に置き換える）。
2. **既存ボタンをつなぐ**
   * `BattleScene` の駒・技ボタンは現在 `CharacterManager.OnButtonClick` 宛て。
   * 駒のクリックは表示時に結び付けたIDで `SelectActor`、技ボタンの `Attack1/2/3` は `SelectSkill(0/1/2)` に渡す。
   * Inspectorと実行時 `AddListener` の両方から同じ操作が届かないよう確認する。戻る・詳細表示など別のイベントは保持する。
3. **方向と対象を入力する**
   * 物理十字キーと画面上の方向ボタンを同じ処理に集め、押した方向を `SetFacing` に渡す。盤面クリックは `SelectTarget`。
   * 画面の上はYの減少。2Pで左右反転表示する場合、セルは `幅−1−x`、方向は `−dx` に変換する。同じ変換を描画・当たり判定・キー入力で共有し、送信前に再度反転しないようにする。
4. **照準を描く**
   * `PreviewChanged` で範囲と対象カーソルを別レイヤーに描く。前回のハイライトを消しても地形や駒は残り、ハイライト越しに対象をクリックできるようにする。
   * 決定は `ConfirmAsync`、取消は `Cancel`。確定可否、相手の手番、通信待ち、拒否理由はUseCaseの表示状態に従う。
5. **サーバー結果を描く**
   * 既存の `BattleDataForOnline.Changed → ViewManager.ChangeView(type)` を利用する。
   * 描画時の `uniqueGrids.RemoveAt(0)` を取り除き、地形の追加と消滅の両方を反映する。
   * HP・コストはSOの確定値で描画し、演出は通知中に複製した `CurrentEvent` を順番に再生する。押し出しなどの移動はコルーチン等でフレームをまたぐ（現行 `CharacterViewManager` の同一フレーム内 `while` ループは差し替え対象）。
6. **退出・再入場**
   * 無効化時に入力・Preview・アダプター通知の購読を外し、画面側の待機と演出を終了する。
   * 再有効化時は保存済みの盤面から描き直す。再入場で1回の操作が2回処理される問題をここで検出する。

---

## 3. 並行作業と完了確認

* **契約共有前**: ボタン接続の棚卸し、盤面座標の相互変換、オーバーレイ描画を進める。
* **契約共有後**: テスト用の盤面と偽Gatewayで、攻撃方向変更・取消・送信中表示を確認する。仮のデータはテスト専用に置き、本番のアセットへ固定配置を残さない。
* **結合確認（取りまとめ担当: mira）**:
  * ローカルDockerに2人で入り、両視点で表示したマスと送ったマスが一致すること、押し出し・撃破後の位置やHPが両者でそろうこと、1回の攻撃で演出が1回だけ再生されることを確認する。
  * shinnから送信した座標・`revision`・`command ID`、asparaからその時の期待範囲を受け取れば、不一致が入力変換・範囲計算・通信のどこで起きたかを切り分けられる。