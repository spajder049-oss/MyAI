# MyAI

**Version:** 1.1.0

MyAI is a local C# and Avalonia desktop application built on Ollama.

## Requirements

- .NET 10 SDK
- Ollama

## Setup

```bat
ollama pull nomic-embed-text
ollama pull gemma3:4b
```

Run the application from the project directory:

```bat
dotnet run
```

On Windows, `start_myai.bat` can start Ollama, download the required models, create the local `akvin1.0` model, and launch the application.

## Publish

Windows:

```bat
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

macOS on Apple silicon:

```bat
dotnet publish -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true
```

The published application is written to `bin/Release/net10.0/<platform>/publish/`.

## License

This project is available under the MIT License. See [LICENSE](LICENSE).
