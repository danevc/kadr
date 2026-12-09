# Кадр

Кадр — видеоплеер для Windows с редактором таймкодов. Подходит для обычного просмотра и для разметки длинных записей, лекций и выступлений. В MP4 таймкоды сохраняются внутри файла как главы и переносятся вместе с видео.

[Скачать для Windows x64](https://github.com/danevc/kadr/releases/latest/download/Kadr-windows-x64.zip) · [Что нового](CHANGELOG.md) · [English](#english)

![Кадр воспроизводит видео со списком таймкодов справа](docs/screenshot.webp)

## Возможности

- Отдельное окно для каждого видео, полноэкранный режим, регулировка скорости и запоминание позиции просмотра.
- Шкала с сегментами по главам, подсказками и миниатюрами. Боковую панель таймкодов можно расширить или свернуть.
- Отдельный режим редактирования. Можно добавить таймкод, задать название, ввести время с точностью до миллисекунд или изменить его перетаскиванием. Для удаления нужно подтверждение.
- Сохранение таймкодов в MP4 без перекодирования. Если на выбранном месте уже есть таймкод, при добавлении плеер ищет свободную позицию впереди.

## Как начать

1. Распакуйте ZIP целиком и запустите `Kadr.exe`. Сборка включает среду .NET и проверена на Windows 11 x64.
2. Откройте видео через `Ctrl+O` или перетащите его в окно. Плеер рассчитан на MP4, MOV и WMV. Воспроизведение зависит от системных декодеров.
3. Для работы с таймкодами, миниатюрами и покадровой навигацией установите [FFmpeg и FFprobe для Windows](https://ffmpeg.org/download.html#build-windows) и добавьте папку с ними в `PATH`. Обычное воспроизведение и перемотка работают с системными декодерами.
4. Откройте **Таймкоды → Редактировать таймкоды**. Кнопка со стрелкой рядом с «Добавить таймкод» принимает строки вида `0:00 Вступление`. Отметки на занятом времени пропускаются. Чтобы записать изменения в исходный MP4, нажмите **Сохранить** или `Ctrl+S`.

Если первая глава начинается позже нуля, другие плееры могут показать служебную главу «До первой главы». Кадр скрывает её.

| Клавиши | Действие |
| --- | --- |
| `Пробел` | Воспроизведение или пауза |
| `←` / `→` | Перемотка на пять секунд |
| `Ctrl` или `Shift` + `←` / `→` | Шаг на один кадр |
| `↑` / `↓` | Изменение громкости |
| `F11` | Полноэкранный режим |

### Сборка из исходников

Нужен .NET 10 SDK. Первая команда запускает плеер из репозитория. Вторая создаёт автономную сборку.

```powershell
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -o bin/Publish
```

## English

Kadr is a Windows video player with a timestamp editor. Use it for everyday playback or to mark sections in long recordings, lectures, and talks. In MP4 files, timestamps are saved as embedded chapters and travel with the video.

[Download for Windows x64](https://github.com/danevc/kadr/releases/latest/download/Kadr-windows-x64.zip) · [Changelog](CHANGELOG.md#english) · [Русский](#кадр)

### Features

- Independent playback windows, full-screen mode, playback speed controls, and saved playback positions.
- A segmented timeline with chapter labels and thumbnail previews. The timestamp sidebar is resizable and collapsible.
- A separate editing mode for adding, renaming, and removing timestamps. Enter millisecond values directly or drag the time field to adjust them. Deletion requires confirmation.
- Save timestamps into MP4 files without re-encoding. Adding a timestamp at an occupied position finds the next available position ahead.

### Getting started

1. Extract the entire ZIP and run `Kadr.exe`. This build includes the .NET runtime and was tested on Windows 11 x64.
2. Open a video with `Ctrl+O` or drag it into the window. Kadr targets MP4, MOV, and WMV. Playback depends on the system codecs.
3. Install [FFmpeg and FFprobe for Windows](https://ffmpeg.org/download.html#build-windows) and add their folder to `PATH` for timestamp tools, thumbnails, and frame stepping. Standard playback and seeking use the system codecs.
4. Choose **Таймкоды → Редактировать таймкоды** (*Timestamps → Edit timestamps*) in the Russian-language interface. The arrow button next to *Add timestamp* imports lines such as `0:00 Introduction` and skips occupied positions. To write changes to the original MP4, select **Сохранить** (*Save*) or press `Ctrl+S`.

If the first chapter starts after zero, other players may display a placeholder chapter before it. Kadr hides this chapter.

| Shortcut | Action |
| --- | --- |
| `Space` | Play or pause |
| `←` / `→` | Seek backward or forward five seconds |
| `Ctrl` or `Shift` + `←` / `→` | Step one frame |
| `↑` / `↓` | Adjust volume |
| `F11` | Toggle full-screen mode |

### Build from source

Install the .NET 10 SDK. Run `dotnet run` from the repository. To make a self-contained Windows x64 build, run `dotnet publish -c Release -r win-x64 --self-contained true -o bin/Publish`.
