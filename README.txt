Моя ИИ: локальное приложение (C# + Avalonia) поверх Ollama.
Версия: 1.1.0

1. Установите Ollama (ollama.com) и .NET 10 SDK (dotnet.microsoft.com).
2. В терминале:
     ollama pull nomic-embed-text      (память)
     ollama pull gemma3:4b             (модель; для мощного ПК берите больше)
3. В папке проекта:
     dotnet run
4. Готовая программа:
     Windows:    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
     Mac (M1+):  dotnet publish -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true
   Результат: bin/Release/net10.0/<платформа>/publish/
