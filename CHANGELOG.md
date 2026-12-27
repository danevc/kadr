# Что нового

## [0.4.1](https://github.com/danevc/kadr/releases/tag/v0.4.1)

- Исправлена обрезка MP4 и MOV до конца файла. При расхождении длительности Кадр проверяет временные метки и размеры видеопакетов, а также конец звуковых дорожек.

## [0.4.0](https://github.com/danevc/kadr/releases/tag/v0.4.0)

- Поворот видео на 90° вправо во время просмотра, в том числе на паузе.
- Сохранение поворота в исходный MP4, M4V или MOV с одной видеодорожкой. Видео, звук и таймкоды остаются в файле без перекодирования.
- Компактное меню скорости и кнопки скорости и полноэкранного режима без рамок.
- Исправлен отступ между заголовком и кнопками в окнах подтверждения.

## [0.3.0](https://github.com/danevc/kadr/releases/tag/v0.3.0)

- Запись глав в MOV, MKV, WebM, M4V, WMV и ASF в дополнение к MP4, без перекодирования видео и звука.
- Редактирование названия и времени прямо в списке. Значок часов подставляет текущую позицию, а запись в файл требует подтверждения.
- Текущая глава рядом со временем воспроизведения открывает боковую панель.
- Русский и английский интерфейс, анимированные переключатели в настройках и ползунок шага перемотки от 1 до 60 секунд.
- Стеклянная иконка, обновлённые окна импорта и подтверждения, первый доступный кадр при открытии видео.

## [0.2.1](https://github.com/danevc/kadr/releases/tag/v0.2.1)

- Аппаратное декодирование через libmpv с автоматическим переходом на программное декодирование.
- Вывод кадров по сигналу libmpv прямо в буфер WPF. В оконном режиме размер буфера учитывает область просмотра.
- Свечение обновляется на каждом кадре. Размытие рассчитывается по уменьшенному изображению, что снижает нагрузку на 3D.
- Настройка «Свечение вокруг видео» применяется сразу и сохраняется между запусками.

## [0.2.0](https://github.com/danevc/kadr/releases/tag/v0.2.0)

- Встроенный libmpv для воспроизведения, точной перемотки и покадрового шага. Поддерживаются MP4 со звуком PCM, включая дорожки с тегом ipcm.
- Двойной щелчок по видео переключает полноэкранный режим. При переключении окно сразу меняет размер.
- Настройка «Открывать видео без звука», переключение звука по значку динамика и выдвижной ползунок громкости.
- Анимации открытия и закрытия окна и кнопки воспроизведения.


## [0.1.1](https://github.com/danevc/kadr/releases/tag/v0.1.1)

- Импорт и копирование таймкодов текстом с миллисекундами.
- Настройки восстановления позиции и шага перемотки стрелками на 1, 5 или 30 секунд.
- Исправления сохранения глав MP4 при наличии служебных дорожек.
- Обновлённая иконка видеофайлов.


## [0.1.0](https://github.com/danevc/kadr/releases/tag/v0.1.0)

Первый публичный релиз для Windows x64.

- Воспроизведение в отдельных окнах, полноэкранный режим, скорость, громкость и восстановление позиции.
- Таймкоды в боковой панели и на шкале. Предпросмотр кадра, перемотка на паузе и покадровый шаг.
- Редактор встроенных глав MP4. Добавление без дубликатов, переименование, ввод и перетаскивание времени, удаление с подтверждением. Сохранение без перекодирования.
- Тёмный интерфейс с анимациями, подсветкой вокруг видео и системными медиаклавишами.

## English

### [0.4.1](https://github.com/danevc/kadr/releases/tag/v0.4.1)

- Fixed trimming MP4 and MOV to the end of the file. When durations differ, Kadr checks video packet timestamps and sizes and the end of each audio track.

## [0.4.0](https://github.com/danevc/kadr/releases/tag/v0.4.0)

- Rotate video 90° clockwise during playback or while paused.
- Save rotation directly to MP4, M4V, or MOV files with one video track. Video, audio, and chapters are preserved without re-encoding.
- Narrower speed menu and borderless speed and fullscreen controls.
- Fixed spacing between the heading and buttons in confirmation dialogs.

### [0.3.0](https://github.com/danevc/kadr/releases/tag/v0.3.0)

- Write chapters into MOV, MKV, WebM, M4V, WMV, and ASF in addition to MP4, without re-encoding video or audio.
- Edit chapter names and times directly in the list. The clock button uses the current playback position, and writing to the file requires confirmation.
- Open the sidebar by clicking the current chapter next to the playback time.
- Russian and English UI, animated settings toggles, and a seek interval slider from 1 to 60 seconds.
- New glass icon, restyled import and confirmation dialogs, and the first available frame when opening a video.

### [0.2.1](https://github.com/danevc/kadr/releases/tag/v0.2.1)

- Hardware decoding through libmpv with automatic software fallback.
- Frame-driven rendering directly into the WPF buffer, sized to the viewport in windowed mode.
- Ambient glow updates every frame and blurs a small image to reduce 3D load.
- The ambient glow setting takes effect immediately and persists between launches.

### [0.2.0](https://github.com/danevc/kadr/releases/tag/v0.2.0)

- Bundled libmpv for playback, exact seeking, and frame stepping. Supports MP4 with PCM audio, including ipcm tracks.
- Double-click the video to toggle fullscreen. The window switches sizes immediately.
- Start videos muted, toggle sound with the speaker button, and reveal the volume slider on hover.
- Opening and closing animations and animated play/pause feedback.


### [0.1.1](https://github.com/danevc/kadr/releases/tag/v0.1.1)

- Import and copy timestamps with millisecond precision.
- Configure resume and arrow-key seek intervals of 1, 5, or 30 seconds.
- Fix MP4 chapter saving for files with auxiliary tracks.
- Updated video file icon.

### [0.1.0](https://github.com/danevc/kadr/releases/tag/v0.1.0)

First public release for Windows x64.

- Independent playback windows, full-screen mode, speed and volume controls, and saved playback positions.
- Timestamps in the sidebar and on the timeline. Thumbnail previews, paused seeking, and frame stepping.
- An embedded MP4 chapter editor. Duplicate-free insertion, renaming, time entry and dragging, and deletion with confirmation. Save chapters without re-encoding.
- Dark interface with animations, ambient lighting around the video, and system media keys.
