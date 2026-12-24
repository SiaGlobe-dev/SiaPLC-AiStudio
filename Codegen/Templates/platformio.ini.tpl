; MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT
; Сгенерировано SiaPLC-AiStudio @@GENERATED_AT@@.
; Проект: @@PROJECT_TITLE@@ · плата @@BOARD_NAME@@
; Это черновик: не прошивать без проверки силовой части и аппаратных защит.

[platformio]
; Образ LittleFS собирается из папки data (живые JSON проекта).
data_dir = data
; Общие библиотеки на все проекты студии: одна копия вместо .pio у каждого проекта.
libdeps_dir = @@LIBDEPS_DIR@@

[env:@@ENV_NAME@@]
platform = espressif32@6.13.0
board = @@BOARD@@
framework = arduino
monitor_speed = 115200
upload_speed = 921600

; ESP32-S3 DevKitC-1 N16R8: 16 МБ flash, 8 МБ OPI PSRAM.
board_build.flash_mode = qio
board_build.psram_type = opi
board_build.flash_size = 16MB
board_upload.flash_size = 16MB
board_build.partitions = default_16MB.csv
; Живые JSON проекта (программы, группы, очередь, настройки) — в образе LittleFS.
board_build.filesystem = littlefs

; Если реестр PlatformIO отдаёт 403 на скачивании, поставьте NeoPixel с GitHub:
; pio pkg install -d . --library "https://github.com/adafruit/Adafruit_NeoPixel/archive/refs/tags/1.15.5.zip"
lib_extra_dirs =
    @@LIBLIBS_DIR@@

build_flags =
    -DCORE_DEBUG_LEVEL=1

; Прошивка большая из-за встроенных HMI-файлов; это нормально для N16R8.
