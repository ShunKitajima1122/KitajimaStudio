# KitajimaStudio

Novation FLkey 37をUSB接続し、Windowsの既定のスピーカーやヘッドホンでピアノを演奏する小さなアプリです。FLkey 37で動作を確認しています。

## 使い方

1. FLkey 37をUSBで接続し、`KitajimaStudio.exe` を起動します。
2. 「接続済み」と表示されたら、FLkeyの鍵盤を弾きます。画面の鍵盤もマウスで弾けます。
3. 左端のノブで、音量を 0〜200% の範囲で調整できます。起動時の音量は100%です。画面のノブは上下のドラッグ1ピクセルにつき、本体のノブはMIDI値の変化1段階につき、音量が2ポイント変わります。本体ノブの最初の入力は位置の基準に使います。物理的な端まで回ったら、Shiftを押したままノブを戻すと設定値を保ったまま回し直せます。

和音、打鍵の強さ、サステインペダルに対応しています。ポートが使用中の場合は、FL Studioなどポートを使っているアプリを閉じてから「再接続」を押してください。

メイン画面には、FLkey 37の上面と同じ位置関係でパッド、ノブ、ホイール、各種ボタンが並びます。パッドを押すと点灯し、ノブとホイールは入力値に追従します。ノブの角度は、最初のMIDI値が届くか、画面でノブを操作したときに表示します。再生、録音、Shiftなど、FLkeyがMIDIで通知するボタンも点灯します。Scaleは有効中に点灯します。LCDには表示音域と接続状態が出ます。本体または画面の **Preset ▲▼** でパッドモードを、**Channel Rack ▲▼** で選択中のモードのページを切り替えます。各モードは最後に開いたページを覚えます。

接続時に本体をDAWモードにして、パッドをChannel Rack、ノブをChannel Volumeに設定します。「DAW OFFLINE」でも鍵盤とホイールは使えます。パッドやノブが反応しない場合は「再接続」でモードを戻してください。Octave、Settingsなど、本体内で処理されるボタンの押下は表示されません。

### パッドモード

| モード | ページと操作 |
| --- | --- |
| 楽器選択 | 2ページ、32種類の鍵盤音色 |
| エフェクト選択 | 1ページ目はHall、Room、Plate、Off。2ページ目はEcho、Chorus、Off。選択したエフェクトの量をModulationで調整 |
| ドラムモード | 1ページ目はキック、スネア、ハイハットなど。2ページ目はボンゴ、コンガなど。パッドの打鍵の強さが発音に反映され、録音や4小節ループにも重ねられます。 |

### ピッチとメトロノーム

本体のPitchホイールを動かすと、鳴っている音も含めて上下2半音の範囲で音程が変わります。本体または画面のModulationホイールで、選択したエフェクトの量を0〜200%に調整できます。初期エフェクトはHallです。ホイールの中央が100%、最上部が200%で、画面にエフェクト名と現在値が出ます。最下部まで戻すと新しい残響が加わらなくなり、残っている響きは自然に消えていきます。「Metronome」ボタン（画面では「Metro」）でメトロノームをオン・オフできます。初期値は120 BPMで、左から2つ目のノブで40〜240 BPMに調整できます。本体ノブは、どの位置から回し始めても、左端まで回すと40 BPM、右端まで回すと240 BPMになります。4拍ごとに1拍目を高い音で鳴らします。

### 録音と再生

本体または画面の「●」で録音を始め、鍵盤を弾き、「■」で録音を終えます。「▶」で先頭から再生し、再生中に「■」を押すと停止します。録音中の「●」でも録音を終えられます。打鍵のタイミング、強さ、サステイン、ピッチベンドを記録し、画面の鍵盤で弾いた音も入ります。「保存」で演奏を `.kst` ファイルに保存し、「開く」で再読込できます。「MIDI書き出し」ではノート、音色、サステイン、ピッチベンド、Modulationの値を `.mid` に書き出します。ドラム音は標準MIDIのチャンネル10に書き出します。エフェクトの種類と処理後の音はKitajimaStudioの録音再生に反映されます。MIDIファイルにはModulationのコントローラー値が入ります。

「4小節ループ」を選んで録音すると、4/4の4小節が繰り返されます。次の周回から直前の演奏が再生され、その上に別の音を重ねられます。ループ再生中の「●」で重ね録りを始め、もう一度「●」を押すと再生だけ続きます。「■」で終了し、「新規」で空の録音に切り替えます。ループのテンポは停止中に変更できます。

### オクターブの表示

FLkey本体でオクターブを変更すると、次に鍵盤を弾いたときに変更後の音程が届きます。現在の表示範囲を外れる音を弾くと、画面の鍵盤も移動します。本体と画面の音域を正確にそろえるには、画面の「音域を同期」を押して、FLkeyの一番左の白鍵を弾いてください。

## ゲーム

FLkey 37 を USB で接続し、メイン画面の「ゲーム」から遊びたい項目を選んで「開始」を押します。

### 記憶力テスト

青く光るパッドの順番を覚え、「同じ順に押してください」と表示されたら本体のパッドを順に押します。パッドごとに異なる音があり、正解すると緑に光って同じ音が鳴ります。不正解だと赤に光って失敗音が鳴ります。ラウンドをクリアするたびに、1つ長い新しい順番がランダムに選ばれます。

### リズムゲーム

「曲」から選んで開始します。曲の直前には、テンポに合わせてキックが1拍ずつ、計4回鳴ります。上段と下段の一番右のパッドが白く点灯します。青い光は曲の1拍につき4列進みます。右端が黄色に変わるタイミングに合わせて、その段の一番右を押してください。押すたびに判定結果が表示され、曲が終わると判定ごとの回数が表示されます。

| 曲 | テンポ | リズム |
| --- | ---: | --- |
| 青いステップ | 120 BPM | 4分音符中心 |
| 街角シンコペーション | 144 BPM | 裏拍に入るメロディー |
| 夜行スウィング | 156 BPM | 長短のあるスウィング |
| 疾走ライン | 180 BPM | 8分音符の連打と休符 |

クラシック12曲は、Mutopia Project が Public Domain として公開している楽譜の冒頭を、約17〜26秒のピアノ譜面にしたものです。再生用の音符は両手のパートから採り、パッドのお題には主に旋律の音を使っています。

| 曲 | 作曲者 | 出典 |
| --- | --- | --- |
| エリーゼのために | ベートーヴェン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=931) |
| トルコ行進曲 K.331 | モーツァルト | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=108) |
| 歓喜の歌 | ベートーヴェン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=528) |
| 平均律クラヴィーア曲集 第1巻 第1番 前奏曲 BWV 846 | J. S. バッハ | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=5) |
| ジムノペディ 第1番 | サティ | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=37) |
| アラベスク Op.100-2 | ブルグミュラー | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=203) |
| ソナチネ Op.36-1 第1楽章 | クレメンティ | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=804) |
| トロイメライ Op.15-7 | シューマン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=504) |
| 雨だれの前奏曲 Op.28-15 | ショパン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=471) |
| 子犬のワルツ Op.64-1 | ショパン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=483) |
| トロルドハウゲンの婚礼の日 Op.65-6 | グリーグ | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=781) |
| エンターテイナー | ジョプリン | [Mutopia](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=263) |

判定は右端への到達時刻（校正済みの場合は遅延補正後）を基準に、早押し・遅押しの両方に適用します。判定範囲が重なったら、押した段にあるお題のうち、時刻が最も近いものを優先します。

| 判定 | 基準時刻からのずれ |
| --- | --- |
| PERFECT | 41.67 ms 以内 |
| GREAT | 41.67 ms 超〜83.33 ms 以内 |
| GOOD | 83.33 ms 超〜108.3 ms 以内 |
| MISS | 108.3 ms 超〜125 ms 以内 |

判定範囲内で違うパッドを押した場合や、時間内に押せなかったお題も MISS です。判定できるお題がないときに押すと空振りになります。

「校正」を押すと、青い光が1列25 msの速さで左端から右に流れます。0.5秒ごとに光が右端に着いて黄色に変わり、音が鳴るので、右端のどちらかを押してください。7回の測定がそろうまで約4秒が目安です。45秒以内にそろわない場合は校正を終了します。7回の測定の中央値を入力判定に反映し、次回起動用にこのPCへ保存します。

ゲームでは FLkey の DAW 用 MIDI 入出力を使います。ポートが使用中と表示されたら、FL Studio などを閉じて再挑戦してください。

## ビルド

64ビット版Windowsと、Windowsにインストールされている .NET Framework 4.x のC#コンパイラーを使用します。追加のNuGetパッケージは不要です。リポジトリのルートでPowerShellから実行してください。

```powershell
New-Item -ItemType Directory -Path build -Force | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /win32icon:assets\KitajimaStudio.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:build\KitajimaStudio.exe src\Piano.cs src\HallReverb.cs src\PerformanceEffects.cs src\PadPages.cs src\PianoRecording.cs src\RecordingTake.cs src\Window.cs src\FlkeyPanel.cs src\PadGameWindow.cs src\PadGame.cs src\RhythmGame.cs src\RhythmSong.cs src\ClassicalRhythmSongs.cs src\FlkeyPads.cs
if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました。' }
& .\build\KitajimaStudio.exe
```

## 音源と商標

ピアノ音はWindowsにある `%WINDIR%\System32\drivers\gm.dls` を実行時に読み込んで再生します。音源ファイルはこのリポジトリに含まれていません。

KitajimaStudio は非公式のアプリで、NovationおよびFocusriteとは提携していません。NovationとFLkeyはそれぞれの権利者に帰属する商標です。
