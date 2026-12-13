Папка для рисования картинок.

Проще всего: запустите в корне проекта файл setup_images.bat. Он сам скачает
sd-cli.exe (stable-diffusion.cpp) и небольшую модель SD-Turbo сюда, в эту папку.

Вручную: положите сюда
  1. sd-cli.exe (и все .dll из того же архива) с github.com/leejet/stable-diffusion.cpp/releases
  2. один файл модели .safetensors (подойдёт SD-Turbo)

Для других моделей (Z-Image, FLUX и т.д.) создайте здесь файл args.txt с параметрами
через пробел (пути без пробелов, относительно этой папки), например:
  --diffusion-model model.gguf --vae ae.safetensors --llm text.gguf --cfg-scale 1.0 --steps 8 -W 512 -H 512

Готовые картинки сохраняются в Изображения\Akvin.
Чтобы нарисовать, напишите Akvin: «нарисуй кота в космосе».
