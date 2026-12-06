# KitajimaStudio

Novation FLkey 37をUSB接続し、Windowsの既定のスピーカーやヘッドホンでピアノを演奏する小さなアプリです。FLkey 37で動作を確認しています。

## 使い方

1. FLkey 37をUSBで接続し、`KitajimaStudio.exe` を起動します。
2. 「接続済み」と表示されたら、FLkeyの鍵盤を弾きます。画面の鍵盤もマウスで弾けます。
3. 音量は右下のスライダーで 0〜200% に調整できます。鳴っている音を止めるには「消音」を押します。

和音、打鍵の強さ、サステインペダルに対応しています。ポートが使用中の場合は、FL Studioなどポートを使っているアプリを閉じてから「再接続」を押してください。

### オクターブの表示

FLkey本体でオクターブを変更すると、次に鍵盤を弾いたときに変更後の音程が届きます。現在の表示範囲を外れる音を弾くと、画面の鍵盤も移動します。本体と画面の音域を正確にそろえるには、画面の「音域を同期」を押して、FLkeyの一番左の白鍵を弾いてください。

## パッド記憶ゲーム

1. FLkey 37 を USB で接続して、「ゲーム」→「開始」を押します。
2. 16 個のパッドのうち青く光ったパッドの順番を覚えます。「同じ順に押してください」と表示されたら、本体のパッドを順に押します。
3. 青く光るときはパッドごとに異なる音が鳴ります。正解すると緑に光って同じ音が鳴り、不正解だと赤に光って失敗音が鳴ります。ラウンドをクリアするたびに順番が 1 つ増えます。終了後は「再挑戦」で最初から遊べます。

ゲームでは FLkey の DAW 用 MIDI 入出力を使います。ポートが使用中と表示されたら、FL Studio などを閉じて再挑戦してください。

## ビルド

64ビット版Windowsと、Windowsにインストールされている .NET Framework 4.x のC#コンパイラーを使用します。追加のNuGetパッケージは不要です。リポジトリのルートでPowerShellから実行してください。

```powershell
New-Item -ItemType Directory -Path build -Force | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:build\KitajimaStudio.exe src\Piano.cs src\Window.cs src\PadGame.cs src\FlkeyPads.cs
if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました。' }
& .\build\KitajimaStudio.exe
```

## 音源と商標

ピアノ音はWindowsにある `%WINDIR%\System32\drivers\gm.dls` を実行時に読み込んで再生します。音源ファイルはこのリポジトリに含まれていません。

KitajimaStudio は非公式のアプリで、NovationおよびFocusriteとは提携していません。NovationとFLkeyはそれぞれの権利者に帰属する商標です。
