; MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT
; Сгенерировано SiaPLC-AiStudio @@GENERATED_AT@@.
; Проект: @@PROJECT_TITLE@@ · плата @@BOARD_NAME@@
; Гирлянда WS2812B на ESP32-S3: 8 эффектов, страница с телефона, кнопка.

[platformio]
; Общие библиотеки на все проекты студии.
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
; JSON проекта лежат в data/templates и уходят на плату образом LittleFS.
board_build.filesystem = littlefs

lib_extra_dirs =
    @@LIBLIBS_DIR@@

build_flags =
    -DCORE_DEBUG_LEVEL=1
