# TICPIC

Простая запись экрана для Windows: выделил область, записал, на паузу, сохранил MP4.

Разработчик: [Harman Osh](https://github.com/HarmanOSH)  
Репозиторий: [github.com/HarmanOSH/TICPIC](https://github.com/HarmanOSH/TICPIC)

<p align="center">
  <img src="brand/ticpic.png" alt="TICPIC" width="160">
</p>

Друзьям достаточно установщика — .NET 8 ставить не нужно. FFmpeg скачивается сам при первом запуске (нужен интернет).

## Что умеет

- Запись произвольной области или текущего монитора
- Пауза без обрыва ролика
- Курсор в кадре (можно выключить)
- Микрофон или тишина
- Три качества: Быстро 24 fps, Норм 30 fps, Ультра 60 fps
- Горячие клавиши Плей / Пауза / Стоп
- После стопа — сохранить, скопировать файл в буфер, открыть папку
- Крестик прячет в трей, полный выход — из меню у иконки
- Рамка области: голубая при выборе, красная на записи, жёлтая на паузе

Захват идёт через DXGI Desktop Duplication (правильный монитор и GPU), кодирует FFmpeg: NVENC / AMD AMF / Intel QSV, иначе CPU x264.

## Установка

Скачай `TICPIC-Setup-1.0.0.exe` из [Releases](https://github.com/HarmanOSH/TICPIC/releases) и запусти. Ставится без прав администратора в `%LocalAppData%\Programs\TICPIC`.

Windows может написать «неизвестный издатель» — установщик не подписан платным сертификатом. **Подробнее → Выполнить в любом случае**.

Системные требования: Windows 10 (1809+) / 11, 64-bit.

При первом запуске в `%LocalAppData%\TICPIC\ffmpeg\` качается FFmpeg essentials (~100 МБ архив, на диске ~196 МБ).

## Как пользоваться

1. Выбери микрофон (или «Без звука») и качество.
2. **Выделить область** или **Этот экран**. Справа появляется бар.
3. Старт / пауза / стоп на баре или горячими клавишами.
4. После стопа задай имя файла и нажми **Сохранить**.

Настройки: `%LocalAppData%\TICPIC\settings.json`.

## Горячие клавиши

| Действие | По умолчанию |
| --- | --- |
| Плей | `Ctrl+Alt+G` |
| Пауза | `Ctrl+Alt+P` |
| Стоп | `Ctrl+Alt+S` |

Клик по полю в окне настроек → нажми своё сочетание. Можно и одну клавишу.

## Собрать из исходников

Нужен [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build Ticpic.App\Ticpic.App.csproj -c Release
.\Ticpic.App\bin\Release\net8.0-windows\TICPIC.exe
```

Установщик (ещё [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
winget install JRSoftware.InnoSetup
.\setup\build.ps1
```

Готовый файл: `dist\TICPIC-Setup-1.0.0.exe`.

Издатель, копирайт и ссылка на репозиторий: `setup/identity.iss` и поля `Company` / `Authors` / `Copyright` в `Ticpic.App/Ticpic.App.csproj`.

## Устройство проекта

```
TICPIC/
  Ticpic.App/                 WPF-приложение .NET 8
    AppHost.cs                трей, хоткеи, сценарий записи
    Views/                    главное окно, бар, сохранение, рамка области
    Services/                 захват DXGI, FFmpeg, микрофон, настройки
    Assets/app.ico            иконка
  setup/                      Inno Setup + build.ps1
  brand/                      исходники иконки
  design/                     визуальные варианты (эталон Герка)
  .github/workflows/          сборка установщика по тегу v*
```

Поток записи: DXGI копирует область в BGRA → pipe в ffmpeg stdin. Пауза режется сегментами и склеивается concat (без BOM в списке файлов).

UI: тёмный корпус `#0A0A0A`, акцент `#E8E2D6`, rec-точка `#FF6F3D`, логотип шрифтом OCR-A BT.

## Как выложить на GitHub

Нужно:

1. Аккаунт GitHub — уже есть: [HarmanOSH](https://github.com/HarmanOSH).
2. Git на компьютере.
3. Вход в GitHub из терминала: `gh auth login` (браузер, HTTPS).
4. В репозиторий **не** попадают `bin/`, `obj/`, `publish/`, `dist/`, FFmpeg и видео — это уже в `.gitignore`. Установщик клади в **Releases**, не в git.

Первый раз:

```powershell
cd "C:\Users\Admin\Desktop\Работа\Проекты\TICPIC"
git init
git add .
git commit -m "Initial commit: TICPIC screen recorder"
gh repo create TICPIC --public --source=. --remote=origin --push
```

Релиз с установщиком:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Тег `v*` запускает Actions: сборка `TICPIC-Setup-*.exe` и GitHub Release. Либо приложи уже собранный `dist\TICPIC-Setup-1.0.0.exe` руками: Releases → Draft a new release.

В GitHub → Settings → General имеет смысл заполнить Description («Простая запись экрана для Windows») и поставить `brand/ticpic.png` как social preview.

## Лицензия

[MIT](LICENSE) © 2026 Harman Osh
