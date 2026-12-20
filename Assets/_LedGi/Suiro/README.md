# Suiro × LED Panel GI

`Assets/Suiro`（光の回廊・8展示版）を LED Panel GI で照らすシーンです。

1. **Tools > LedGi > Build Suiro Gallery (LED GI)** を実行します（1〜2 分）。Suiro の元シーンがなければ先に作られます。
2. `Assets/_LedGi/Suiro/Generated/SuiroLedGi.unity` を開いて Play します。

操作は Suiro と同じです（`Assets/Suiro/README.md`）。加えて 次のキーが使えます。

| キー | 動作 |
| --- | --- |
| G | 建物に当たる LED の光を入／切 |
| H | 全部屋のフォグを入／切（最初は切） |
| C | 演出の切り替え（自動 → 元の映像 → 色の流れ → 光の波 → 鼓動） |
| K / N | 歩く人の表示を入／切 / 人数の切り替え |
| J / L | 人の影の入／切 / 見せ方（実際の濃さ → 濃く強調 → 影だけ） |
| M | 建物の影を焼き込みからレイに切り替え（焼き込みデータを使わない。レイトレ対応 GPU のみ） |

演出は `SuiroShow` が Suiro のマテリアルの色と明るさを変えるもので、LED の表示と建物の光が一緒に動きます。速さや切り替わる間隔は `LED GI` オブジェクトで変えられます。`Assets/Suiro/Shaders/SuiroLED.shader` には、演出用の `SuiroShow` 関数と、光の計算に使う映像を描く `LedGiImage` パスを足しています（Suiro を上書き更新すると消えます）。

## しくみ

パッケージの機能だけで組んでいます。

- **部屋ごとに `LedGiArea` を 1 つ**置き、8 部屋を同時に照らします。隣の部屋とは通路で重ね、**Fade** で受け渡します。
- **部屋の LED はすべて `LedGiPanelGroup` 1 つ**にまとめます（LED は 64 面、`LedGiArea` の上限は 16 枚）。映像は毎フレーム Suiro のマテリアルから描くので、動き・消灯（B）・停止（T）・`SetFeed` がそのまま光に出ます。
- **壁や柱の影は Bake Static** で焼き込みます。光は壁で止まり、出入口からだけ隣へ漏れます。
- **動く物の影は `LedGiTracedShadows`** が出します（LED が曲面なので影マップは使えません）。画面の画素から、いま強く照らしている LED のタイルへレイを飛ばし、遮られた分だけ暗くします。レイトレ対応 GPU では GPU のレイトレーシング（`RayQuery`）を使い、非対応ではボクセルに切り替わります。歩く人は `SuiroWalkers`、キー操作と影の見せ方は `SuiroShadowControls` です。
- 建物のマテリアル `Suiro/LED GI Lit` は、テクスチャと法線マップを読んで `LedGiShade` を呼ぶだけです。
- **フォグは部屋ごと**に、その部屋の LED の光で照らされます。通路では光と同じ **Fade** で隣の部屋のフォグに移ります。

明るさは `LED GI` オブジェクトの **Brightness**、フォグの濃さは **Fog Density**、ボクセルとタイルの細かさは `SuiroLedGiBuilder.Rooms` で変えられます。形状や部屋の設定を変えたら 1 をやり直してください。

## ビルドと動画

**Tools > LedGi > Build Suiro Player** で `Builds/Suiro/SuiroLedGi.exe` を作ります。画面の左上に FPS と ms が出ます。`SuiroLedGi.exe -film 出力.mp4` で全部屋を 1 本の動画に書き出します（`-fog` フォグ入り、`-nobake` 焼き込みなし、`-voxels` ボクセル、`-noshadows` 人の影なし、`-people 人数`。`ffmpeg` が必要）。

`Generated` は約 1 GB あるためリポジトリに含めていません。
