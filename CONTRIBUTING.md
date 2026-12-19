# Como Contribuir com o KalganBridge

Obrigado por ajudar a tornar o **KalganBridge** compatível com ainda mais volantes e jogos de PC!

## Requisitos para Desenvolvimento

- **Windows 10/11 (x64)**
- **.NET 8 SDK** (`dotnet --version` >= 8.0)
- Um volante DirectInput/USB (opcional para rodar os testes unitários e a interface)

## Fluxo Local

```powershell
# 1. Rodar toda a suíte de testes unitários
dotnet test KalganBridge.sln -c Release

# 2. Compilar o aplicativo WPF
dotnet build src\KalganBridge.App\KalganBridge.App.csproj -c Release

# 3. Diagnosticar drivers e inspecionar eixos/botões/FFB de um volante conectado
dotnet run --project tools\KalganProbe -- --quick

# 4. Gerar releases locais (All-in-One + Lite + SHA256SUMS.txt)
powershell -ExecutionPolicy Bypass -File .\build-release.ps1 -Both
```

> Para compilar apenas a versão leve (sem os 4 instaladores embutidos de `drivers\`), use `.\build-release.ps1 -Lite`.

## Estrutura da Solução

- `src/KalganBridge.Core` — lógica pura e multiplataforma (perfis, presets, processamento de direção/pedais, câmbio H, mapeador universal, descritores USB/HID PID e decodificadores FFB).
- `src/KalganBridge.Infrastructure` — integração Windows (DirectInput/SharpDX, motor FFB `WheelEffects`, servidor USB/IP, `vJoy`, `ViGEmBus`, `HidHide`, macros de teclado e watcher de jogos).
- `src/KalganBridge.App` — interface WPF dark, bandeja Win32 e inicialização automática.
- `tools/KalganProbe` — utilitário CLI para inspecionar VID/PID, eixos, botões e efeitos FFB de volantes físicos.
- `tests/` — testes unitários xUnit (`KalganBridge.Core.Tests` e `KalganBridge.Infrastructure.Tests`).

## Diretrizes para Pull Requests

1. **Mantenha o hot-path leve:** evite alocações (LINQ, `.ToList()`, `new` em arrays/coleções) dentro de `UniversalMapper.MapWheel`, `WheelEffects.Update`, `LogitechReportEncoder.Encode` e `KeyboardMacroOutput.Update`.
2. **Adicione ou atualize testes:** toda mudança em `Core` ou na lógica de FFB/USB em `Infrastructure` deve vir acompanhada de testes unitários passando em `dotnet test KalganBridge.sln -c Release`.
3. **Suporte a novos volantes:** inclua o relatório de saída de `dotnet run --project tools\KalganProbe -- --quick` (VID/PID, eixos, botões e efeitos FFB suportados) para validar presets e templates.
4. **Sem binários gerados no commit:** nunca envie `bin/`, `obj/`, `release/` ou arquivos temporários.
5. **Licença:** contribuições enviadas a este repositório são licenciadas sob a licença **MIT** (`LICENSE`).
