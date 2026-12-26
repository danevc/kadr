# Кадр

Кадр — видеоплеер для Windows с редактором таймкодов. Подходит для обычного просмотра и для разметки длинных записей, лекций и выступлений. Таймкоды сохраняются внутри файла и переносятся вместе с видео.

[Скачать для Windows x64](https://github.com/danevc/kadr/releases/latest/download/Kadr-windows-x64.zip) · [Что нового](CHANGELOG.md) · [English](#english)

![Кадр воспроизводит видео со списком таймкодов справа](docs/screenshot.webp)

## Возможности

- Отдельное окно для каждого видео, полноэкранный режим, регулировка скорости и запоминание позиции просмотра.
- Поворот на 90° и сохранение ориентации в исходный MP4, M4V или MOV с одной видеодорожкой без перекодирования.
- Шкала с сегментами по главам, подсказками и миниатюрами. Боковую панель таймкодов можно расширить или свернуть.
- Отдельный режим редактирования. Можно добавить таймкод, задать название, ввести время с точностью до миллисекунд или изменить его перетаскиванием. Для удаления нужно подтверждение.
- Сохранение таймкодов в MP4, MOV, MKV, WebM, M4V, WMV и ASF без перекодирования. Если на выбранном месте уже есть таймкод, при добавлении плеер ищет свободную позицию впереди.

## Как начать

1. Распакуйте ZIP целиком и запустите `Kadr.exe`. Сборка включает среду .NET и проверена на Windows 11 x64.
2. Откройте видео через `Ctrl+O` или перетащите его в окно.
3. Для работы с таймкодами и миниатюрами установите [FFmpeg и FFprobe для Windows](https://ffmpeg.org/download.html#build-windows) и добавьте папку с ними в `PATH`. Для воспроизведения, перемотки и покадрового шага используется libmpv из архива приложения.
4. Откройте панель таймкодов щелчком по названию главы рядом со временем видео. Нажмите карандаш, чтобы редактировать название и время прямо в строках. Кнопка импорта принимает строки вида `0:00 Вступление`. Для записи нажмите **Сохранить в файл** или `Ctrl+S` и подтвердите действие.

Если первая глава начинается позже нуля, другие плееры могут показать служебную главу «До первой главы». Кадр скрывает её.

| Клавиши | Действие |
| --- | --- |
| `Пробел` | Воспроизведение или пауза |
| `←` / `→` | Перемотка на пять секунд |
| `Ctrl` или `Shift` + `←` / `→` | Шаг на один кадр |
| `↑` / `↓` | Изменение громкости |
| `F11` | Полноэкранный режим |

### Сборка из исходников

Нужен .NET 10 SDK. Скрипт загружает LGPL-сборку libmpv для Windows x64 и проверяет SHA-256.

```powershell
./scripts/Get-LibMpv.ps1
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -o bin/Publish
```

### Встраивание в десктопное приложение

Кадр использует тот же элемент `Kadr.KadrPlayer`, который можно разместить внутри другого WPF-окна на Windows. В компонент входят воспроизведение, шкала, панель таймкодов, редактор, импорт, копирование и сохранение в видеофайл. Оконная оболочка управляет заголовком, размером окна и полноэкранным режимом.

Добавьте ссылку на [Kadr.Player.csproj](Kadr.Player/Kadr.Player.csproj) в WPF-проект для `net10.0-windows10.0.19041.0` или более новой версии Windows TFM. Выполните скрипт загрузки libmpv выше, чтобы нативная библиотека попала в сборку хоста. Для таймкодов и миниатюр FFmpeg и FFprobe по-прежнему должны быть в `PATH`.

```csharp
using Kadr;

var player = new KadrPlayer();
container.Children.Add(player); // Например, Grid внутри окна оболочки.
await player.OpenAsync(localVideoPath);
```

Вызывайте методы элемента из WPF-потока. При запросе полноэкранного режима обработайте `FullscreenRequested` в оболочке и передайте фактическое состояние через `SetFullscreen`. Перед закрытием дождитесь `ConfirmCloseAsync()` и отмените закрытие при `false`. Когда элемент окончательно удалён, вызовите `Dispose()`.

Для работы с таймкодами без интерфейса подключите [Kadr.Chapters.csproj](Kadr.Chapters/Kadr.Chapters.csproj). Библиотека принимает путь к локальному файлу. Используйте свежий снимок при записи, чтобы обнаружить внешние изменения файла.

```csharp
var document = await ChapterStore.ReadAsync(localVideoPath);
var updated = await ChapterStore.WriteAsync(document, editedChapters, videoDuration);
```

Учётные данные Immich и скачивание видео остаются в оболочке. Для записи через Кадр передайте локальный файл с правом записи.

## English

Kadr is a Windows video player with a timestamp editor. Use it for everyday playback or to mark sections in long recordings, lectures, and talks. Timestamps are embedded in the file and travel with the video.

[Download for Windows x64](https://github.com/danevc/kadr/releases/latest/download/Kadr-windows-x64.zip) · [Changelog](CHANGELOG.md#english) · [Русский](#кадр)

### Features

- Independent playback windows, full-screen mode, playback speed controls, and saved playback positions.
- Rotate by 90° and save the orientation to the original MP4, M4V, or MOV file with one video track without re-encoding.
- A segmented timeline with chapter labels and thumbnail previews. The timestamp sidebar is resizable and collapsible.
- A separate editing mode for adding, renaming, and removing timestamps. Enter millisecond values directly or drag the time field to adjust them. Deletion requires confirmation.
- Save timestamps into MP4, MOV, MKV, WebM, M4V, WMV, and ASF without re-encoding. Adding a timestamp at an occupied position finds the next available position ahead.

### Getting started

1. Extract the entire ZIP and run `Kadr.exe`. This build includes the .NET runtime and was tested on Windows 11 x64.
2. Open a video with `Ctrl+O` or drag it into the window.
3. Install [FFmpeg and FFprobe for Windows](https://ffmpeg.org/download.html#build-windows) and add their folder to `PATH` for timestamp tools and thumbnails. Playback, seeking, and frame stepping use the bundled libmpv.
4. Click the current chapter next to playback time to open the sidebar. Click the pencil to edit chapter names and times in the list. The import button accepts lines such as `0:00 Introduction`. To write changes, select **Save to file** or press `Ctrl+S` and confirm.

If the first chapter starts after zero, other players may display a placeholder chapter before it. Kadr hides this chapter.

| Shortcut | Action |
| --- | --- |
| `Space` | Play or pause |
| `←` / `→` | Seek backward or forward five seconds |
| `Ctrl` or `Shift` + `←` / `→` | Step one frame |
| `↑` / `↓` | Adjust volume |
| `F11` | Toggle full-screen mode |

### Build from source

Install the .NET 10 SDK and run the dependency setup script above. Run `dotnet run` from the repository. To make a self-contained Windows x64 build, run `dotnet publish -c Release -r win-x64 --self-contained true -o bin/Publish`.
