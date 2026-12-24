; MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT
; Сгенерировано BlockComposer @@GENERATED_AT@@
[platformio]
; Общие библиотеки на все проекты студии.
libdeps_dir = @@LIBDEPS_DIR@@

[env:@@ENV_NAME@@]
platform = espressif32@6.13.0
board = @@BOARD@@
framework = arduino
monitor_speed = 115200
upload_speed = 921600
board_build.flash_mode = qio
board_build.psram_type = opi
board_build.flash_size = 16MB
board_upload.flash_size = 16MB
board_build.partitions = default_16MB.csv
board_build.filesystem = spiffs
lib_extra_dirs =
    @@LIBLIBS_DIR@@
build_flags =
    -DCORE_DEBUG_LEVEL=0
