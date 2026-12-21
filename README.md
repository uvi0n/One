<div align="center">

[<img src="docs/brand/One-Cover.png" width="820" alt="Скачать видеообзор One 2.4.1 в формате MP4">](https://github.com/uvi0n/One/releases/download/v2.4.1/One-Extended.mp4)

# One

**Музыка, быстрые действия и виджеты в одном островке наверху экрана.**

[<img src="docs/brand/releases.svg" width="240" alt="Скачать One 2.4.7 для Windows x64, EXE">](https://github.com/uvi0n/One/releases/download/v2.4.7/One-2.4.7-setup.exe)
[<img src="docs/brand/download-source.svg" width="200" alt="Скачать исходный код One из ветки main, ZIP">](https://github.com/uvi0n/One/archive/refs/heads/main.zip)

Windows 10 / 11 · x64 · [Сайт One](https://uvi0n.github.io/One/) · [Что нового в 2.4.7](https://github.com/uvi0n/One/releases/tag/v2.4.7) · [Все версии](https://github.com/uvi0n/One/releases)

Видео One 2.4.1 · [Полный обзор · 1:14](https://github.com/uvi0n/One/releases/download/v2.4.1/One-Extended.mp4) · [Короткий ролик · 34 с](https://github.com/uvi0n/One/releases/download/v2.4.1/One.mp4)

[Возможности](#что-такое-one) · [Скриншоты](#интерфейс-one) · [Первые шаги](#первые-шаги) · [Карта кода](#карта-кода) · [Сборка](#сборка-для-разработчиков)

</div>

> **Для установки** нужен только [One-2.4.7-setup.exe](https://github.com/uvi0n/One/releases/download/v2.4.7/One-2.4.7-setup.exe) (75,5 МБ, без цифровой подписи). В него уже входят Mix и Blink. ZIP содержит исходный код.

## Что такое One

One — компактная панель в стиле Dynamic Island для Windows. Когда ничего не происходит, она занимает небольшую полоску наверху экрана. Когда играет музыка или нужен инструмент, панель раскрывается под курсором. Стартовый вид — тёмный графит, стекло и синий акцент, без сезонных эффектов. Оформление можно менять на первом запуске и в настройках.

| Возможность | Как это работает |
| --- | --- |
| **Музыка и караоке** | Управляйте проигрывателем, смотрите обложку и синхронизированные строки. Акцент может подстраиваться под обложку. Если основной поиск не находит текст, One пробует запасные источники LiriQo и Karalyr. Караоке зависит от наличия таймингов. |
| **Встроенный микшер** | В разделе «Система → Громкость программ» два столбца: звук ПК и наушники. Отдельная регулировка наушников доступна при совместимом аудиомаршруте. Не нужно ставить Mix отдельным приложением. |
| **Быстрые действия с файлами** | Перетащите файл на остров: доступны полка и действия с файлами. Модуль Blink создаёт ссылку после явного подтверждения, если он включён в сборку. Ссылка действует, пока работает обмен; любой, у кого она есть, может скачать выбранный файл. |
| **Zapret и TG WS Proxy** | Управляйте отдельно установленными утилитами из вкладки «Система» или виджетов. One не устанавливает их драйверы и не включает их без вашего действия. |
| **Рабочий стол и виджеты** | Погода, календарь, таймеры, заметки и буфер обмена. Плитки и вкладки можно подстроить под себя. |
| **Скриншоты и текст** | Выделите область, отредактируйте кадр, распознайте или переведите текст. Для части сетевых функций нужны интернет и настройка выбранного сервиса. |
| **Заряд устройств** | В разделе «Система» доступны показания Windows и дополнительная разовая проверка совместимых устройств через [встроенный BatteryHub](docs/OneWirelessBattery.md). |
| **Оформление** | Светлые и тёмные темы, стекло, изменение размера и персонажи по желанию. Декор можно включать отдельно. |

## Интерфейс One

Реальные кадры интерфейса One 2.4.1 с тестовыми данными. Личные данные, обои и открытые окна не используются.

| Главный экран | Музыка и караоке |
|:--:|:--:|
| <img src="docs/screenshots/home.png" width="370" alt="Главный экран One"> | <img src="docs/screenshots/music.png" width="370" alt="Музыкальный плеер One"> |
| **Календарь** | **Настройки** |
| <img src="docs/screenshots/calendar.png" width="370" alt="Календарь в островке One"> | <img src="docs/screenshots/settings.png" width="370" alt="Настройки One"> |

[Все кадры интерфейса](docs/screenshots) · [Английские кадры](docs/screenshots/en) · [Галерея персонажей](docs/screenshots/characters.png)

## Первые шаги

1. Наведите курсор на остров, чтобы раскрыть панель.
2. Нажмите <kbd>Alt</kbd> + <kbd>Пробел</kbd>, введите `таймер 25` и нажмите <kbd>Enter</kbd>. Запустится таймер на 25 минут. Сочетание для строки команд можно изменить.
3. **Ctrl + Alt + I** возвращает скрытый остров.
4. **Alt + клик** по части острова открывает её параметры в «Ателье».
5. Для звука отдельных приложений откройте **Система → Громкость программ**.

## Карта кода

One написан на C# и WPF. Вход в приложение — [Program.cs](Program.cs). Разметка островка находится в [MainWindow.xaml](MainWindow.xaml), поведение разделено между файлами `MainWindow.*.cs`.

| Задача | Интерфейс | Логика и данные |
| --- | --- | --- |
| Воспроизведение и текст песни | [Плеер](MainWindow.Media.cs) | [Медиасеансы Windows](Services/MediaService.cs) · [Строки и тайминги](Services/LyricsService.cs) |
| Громкость приложений | [Микшер](MainWindow.Mixer.cs) | [Звук Windows](Services/AudioService.cs) · [Модуль Mix](modules/One.MixEngine) |
| Скриншоты и распознавание текста | [Быстрые действия](MainWindow.Actions.cs) | [Захват экрана и OCR](Services/CaptureService.cs) |
| Плитки и таймеры | [Виджеты](MainWindow.Widgets.cs) · [Строка команд](MainWindow.Command.cs) | [Таймер](Services/TimerService.cs) · [Календарь](Services/CalendarService.cs) |
| Заряд периферии | [Карточка устройств](MainWindow.PeripheralBattery.cs) | [Разовая проверка](Services/OneWirelessBattery.cs) |

[Тесты](tests/DynamicIsland.Tests) · [Изменения версий](CHANGELOG.md) · [Исходный HTML страницы проекта](docs/index.html)

## Сборка для разработчиков

На Windows установите .NET 10 SDK и выполните команды из корня репозитория.

~~~powershell
dotnet test tests/DynamicIsland.Tests -c Release
dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true
~~~

При публикации [проекта One](DynamicIsland.csproj) под Windows собирается и звуковой модуль. Сборка модуля обмена файлами описана в [руководстве Blink](tools/BlinkShare/README.md). Для отладки запустите локальную копию с флагом `--one-preview`, чтобы использовать [отдельный профиль](Services/OneProfile.cs).

## Приватность и авторство

[Приватность](PRIVACY.md) · [Безопасность](SECURITY.md) · [Сообщить об ошибке](https://github.com/uvi0n/One/issues/new)

One поддерживает [uvi0n](https://github.com/uvi0n). Проект основан на Atoll. Оригинальные уведомления об авторских правах сохранены в [лицензии MIT](LICENSE).

Другие проекты автора · [Slot — виджеты рабочего стола](https://github.com/uvi0n/Slot) · [Unmute — для Яндекс Музыки и Spotify Desktop](https://github.com/uvi0n/Unmute) · [Hub — запуск приложений](https://github.com/uvi0n/Hub)

[Telegram @uvi0n](https://t.me/uvi0n) · разработка, Twitch и личное
