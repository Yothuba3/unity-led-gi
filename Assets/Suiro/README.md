# SUIRO　光の回廊｜8展示版

Unity 6 URPで、LEDの形や映像が周囲の間接光にどう影響するかを見比べるためのステージです。FPS視点で一周でき、各展示の定点を数字キーで呼び出せます。1 unit = 1 m、Y-upです。

**自作GIをつなぐ前は、LEDと誘導灯以外がほぼ黒く見えます。** 新規シーンの空と環境光は黒に設定しています。Light、Reflection Probe、ベイク光、床反射用の処理、疑似GI、ポストエフェクトは追加しません。既存のRenderer FeatureとProject Settingsも変更しません。別添の `Suiro-8.blend` は形状と質感の確認用です。Blenderのレンダーには発光面による間接光と反射が含まれます。

## 導入と更新

1. `Suiro-8-URP.zip` を展開し、Unity 6 の3D URPプロジェクトに `Assets/Suiro` をコピーします。プロジェクト内で `Assets/Suiro/Data/Pavilion.bytes` というパスになれば正解です。Unityで使う場合はPythonもBlenderも不要です。
2. **4展示版から更新する場合**は、既存の `Assets/Suiro` に同名ファイルを上書きし、新しいファイルを追加します。`.meta` と `Generated` は残してください。旧版と新版を別フォルダーに並べるとC#のクラスが重複します。スクリプトやシェーダーを独自に変更している場合は先に差分を保存してください。
3. 作業中のシーンを保存し、コンパイル完了後に **Tools → Suiro → Create Walkthrough** を実行します。初回は素材のインポート設定を調整し、8展示のシーンを新しく作成します。旧版の生成済みシーンに展示が自動追加されることはありません。
4. 生成されたシーンでPlayを押し、GameビューをクリックするかEnterを押します。初回の保存先は `Assets/Suiro/Generated/Walkthrough/Suiro.unity` です。再実行時には末尾に番号の付いた別フォルダーを作成するため、既存のメッシュやマテリアルの編集内容は残ります。
5. 自作GIのコンポーネントや描画処理を新しいシーンに追加します。カメラは `Walkthrough/Main Camera`、目線の高さは1.62 m、垂直画角は68°です。旧版のシーンに設定したGIは必要に応じて移してください。

同梱のEditor拡張が、頂点・法線・2組のUV・インデックス・カメラの定点データから、UnityネイティブのMesh、Material、Sceneアセットを作成します。生成後は通常のHierarchyで編集できます。Play時に形状の再生成や独自データの読み込みは行いません。建築や金具にはURP/Lit、誘導灯にはURP/Unlit、発光面にはSuiro/LEDを使用します。星やリングの縁などの小さな装飾灯は、Bキーで消灯するために同じシェーダーを使う単色の `Accent` です。

## 操作

| キー | 動作 |
| --- | --- |
| 左クリックまたはEnter / Esc | マウスを固定して操作開始 / 固定解除 |
| WASD / Shift | 移動 / 加速 |
| マウスまたは矢印キー | 視点移動 |
| 1〜8 / R | 指定した展示へワープ / 最後に選んだ定点へ戻る |
| F / Q・E | 飛行に切り替え / 下降・上昇。飛行解除時は飛び始めた位置に戻る |
| B | 全展示のLEDを消灯・再点灯。誘導灯は残る |
| T | LEDシェーダーの時間を停止・再開。Time.timeScaleは変えない |
| P | LEDの粒とキャビネットの目地をまとめて非表示・再表示 |

歩行には3D Physicsを使います。入力はInput Systemと従来のInput Managerに対応し、Bothでは前者を使用します。数字キーとRはマウス固定前にも使えます。歩いて隣室へ入っても、Rの戻り先は自動では変わりません。

`SuiroPlayback` は同一シーンに1つを想定しています。B・T・Pが自作ツールのキーと重なる場合は、Inspectorの **Keyboard Shortcuts** を外してください。Tで一時停止しても、外部から供給する動画やRenderTextureの更新は続きます。

## 順路と比較のポイント

コライダーを2.5 cm間隔で検査した経路例は、全8展示で311.7 m、4展示で入口に戻ると173.3 mです。歩行範囲は `checks/nav.png` に示しています。

01から04まで進み、**04の定点からスクリーンを見て右端を回り、裏側の通路へ**出ます。西の出口から01に戻ると短い周回です。全展示を回る場合はスクリーン裏の中央まで進み、南側の開口部（ワールドX = 31 m）から05へ向かいます。08の出口は01の入口につながります。

| 定点 | 展示 | 確認できること |
| --- | --- | --- |
| 1 | 潮の径 / Tidal Passage | 幅320 mmの縦長パネルを左右に43枚ずつ配置。曲がった列の隙間からの漏れ光と、近づいたときの粒を確認できます。 |
| 2 | 花天 / Flowering Sky | 天井高3.1 mの通路から17 mの吹き抜けへ。幹と28枚の樹冠が、木のルーバーや床、ベンチを照らす範囲を見比べます。 |
| 3 | 雨の林 / Rain Grove | 太さの異なる11本の円柱を水が流れます。Tで映像を止めると、カメラ移動だけがGIに与える影響を確認できます。 |
| 4 | 残照 / Afterglow | 半径12.5 m、開き角200°の曲面。中央の夕日と両端の寒色の分布、裏面の支持柱や斜材への光漏れを確認できます。 |
| 5 | 錦鯉と波紋 / Jade Mirror | 直径17 mの円形LED床の上を歩けます。錦鯉の絵は固定し、シェーダーで水面の波紋と明るさを変化させています。下から天井の木製ルーバーに届く光に注目してください。 |
| 6 | 海月の帳 / Pelagic Veil | 3柄の海月を9枚の曲面に配置。両面加算表示のため、視点を変えると手前と奥の絵が重なります。透過面をGI側がどう扱うかを比較できます。 |
| 7 | 紅葉の風 / Wind Passage | 7基のアーチに沿って紅葉が流れます。連続する暖色の光と、アーチの間に生じる明暗の変化を追えます。 |
| 8 | 月の潮 / Lunar Tide | 直径9.9 mの月と、傾きの異なる3本の光の環。月の明るさがゆっくり変わり、環の映像が周回します。大きな球面と細い発光体の寄与を見比べられます。 |

同じカメラ位置で比較するには、数字キーで定点を選んでからTを押し、Bで消灯・再点灯します。粒や目地によるちらつきを調べるときは、同じ位置でPを切り替えてください。

## GIシステムとの接続

発光メッシュ64個に、それぞれ `Suiro.SuiroDisplay` が付きます。誘導灯と単色の装飾灯は対象外です。`display.exhibit` は展示グループ、`display.media` は下表の素材名です。MeshはCPUから読み取れます。頂点を世界座標に変換する際は `display.Renderer.localToWorldMatrix` を使用してください。発光面と架台・金具は別メッシュです。

| media | 元テクスチャ | 映像の割り当て |
| --- | --- | --- |
| Tide | 3072×1024 | 左右の列で同じ映像を共有。各列は1メッシュで、パネルの隙間もUVに反映 |
| Root | 2048×2048 | Uが円周、Vが高さ。上端がBloomの下端につながる |
| Bloom | 4096×1536 | 28枚が共通の映像の各U区間を使用 |
| Cascade | 1536×2048 | 各柱でUVを繰り返し、位相をずらして配置。V方向に毎秒0.11スクロール |
| Horizon | 4096×1024 | 曲面全体に1枚。Vが高さ |
| Pond | 3072×3072 | 正方形に内接する円を床面に使用 |
| Medusa | 3072×2048 | 横に3柄を並べたアトラス。各面が幅1024 pxの区画を1つ使用 |
| Maple | 4096×768 | アーチごとにUを0.218ずつずらし、毎秒0.044スクロール |
| Sun | 2048×2048 | Uが月の経度、Vが緯度。明るさだけが変化 |
| Orbit | 4096×512 | 内側から順にUを5・5・7回繰り返し、毎秒0.027スクロール |

- `Mesh.uv` は映像座標のUV0です。`Mesh.uv2` はLEDの粒と目地を配置する物理座標（UV1、メートル単位）です。樹冠や球面など幅が変わる曲面では近似です。UV1をライトマップ生成で上書きしないでください。
- `display.Texture` は入力テクスチャそのものです。UVの動き、消灯、発光倍率を反映した映像が必要な場合は、シェーダー時間が有効な描画タイミングで `display.BlitFrame(destination)` を呼びます。入力と異なるリニアARGBHalfのRenderTextureを渡してください。出力は発光倍率適用済みで、粒・目地・形状による切り抜きの適用前です。メッシュのUV0でサンプリングしてください。
- 出力RTのWrap Modeは、CascadeがU・VともRepeat、Root・Bloom・Maple・Sun・OrbitがUのみRepeatです。それ以外の軸はClampを使用します。Medusaの出力は3柄を含む1枚のアトラスです。
- **Medusaは両面描画、加算合成（One / One）、ZWrite Off、Transparentキュー、影の投射なし**です。カメラの不透明深度だけを使うGIではこの面を拾えません。発光メッシュを直接扱う場合は、裏面の発光と遮光の扱いも確認してください。BlitFrameの出力は各面を重ね合わせる前のRGBで、アルファは1です。
- 初期状態では10種類の発光マテリアルを共有します。同じMaterialを参照する面は1回のBlit結果を共用できます。自動BlitやReadbackは行いません。出力解像度、更新頻度、RTの確保と解放は呼び出し側で管理してください。
- Play中に `display.SetFeed(texture)` を呼ぶと、対象メッシュの映像を差し替え、内蔵の動きを止めます。動画ならVideoPlayerなどの出力RTを渡します。`display.SetFeed(texture, true)` では内蔵の動きも残ります。`display.ClearFeed()` で元に戻ります。入力テクスチャは呼び出し側が所有します。
- 生成直後の発光マテリアルは `_Gain=3`、`_Pitch=0.0039` m、`_Cabinet=(0.5,0.5,0.0007,0)` です。Tideだけ幅が0.32 mです。粒と目地はシェーダーで描画します。発光強度はリニアの相対値で、実機の輝度（nit）との校正は行っていません。

```csharp
// シーンを開いた後の初期化時に発光面を列挙する例
var surfaces = UnityEngine.Object.FindObjectsByType<Suiro.SuiroDisplay>(
    UnityEngine.FindObjectsSortMode.None);
foreach (var panel in surfaces)
{
    UnityEngine.Debug.Log($"{panel.exhibit} / {panel.media} / {panel.Mesh.name} / {panel.Texture.name}");
}
```

## 検査範囲

`checks/geometry.txt` に形状や発光面の集計、`checks/nav.png` と `checks/route.txt` にコライダーの平面投影を使った経路検査の結果を収録しています。Unity Editorでのコンパイル、PhysXでの実際の歩行、外部GIとの接続、フレーム時間は未検証です。

## 任意の再生成

形状や素材の生成方法を変更する場合は、展開したZIPの作業用コピーで以下を実行します。生成先の同名ファイルは上書きされます。開発時の環境はPython 3.12、NumPy、SciPy、Pillow、Blender 4.3です。

```sh
python src/geometry.py
python checks/verify.py
python checks/nav.py
```

素材を作り直す場合は、対象に合わせて次のスクリプトを実行します。

| 対象 | スクリプト |
| --- | --- |
| 01・03・04 | `python src/art.py` |
| 02 | `python src/bloom.py` |
| 05 | `python src/pond.py` |
| 06 | `python src/medusa.py` |
| 07 | `python src/maple.py` |
| 08 | `python src/eclipse.py` |
| 木材・石材・コンクリート | `python src/surfaces.py` |

Blender用ファイルの作成コマンドは `blender --factory-startup -b -P src/blender_scene.py -- make` です。Blender上での編集はUnity用のデータに自動反映されません。両方の形状をそろえて変更するときは `src/geometry.py` を編集し、Unityでも再度 **Create Walkthrough** を実行します。
