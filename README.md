<p align="center">
  <img src="assets/logo.png" alt="WheelBridge Logo" width="128" height="128" />
</p>

<h1 align="center">WheelBridge — Ponte Universal de Volantes para PC</h1>

<p align="center">
  <img src="https://img.shields.io/badge/versão-v2.1.0-1D6FE2" alt="Versão v2.1.0" />
  <img src="https://img.shields.io/badge/.NET-8.0%20Windows%20x64-512BD4" alt=".NET 8 Windows x64" />
  <img src="https://img.shields.io/badge/testes-94%20aprovados-4CAF50" alt="94 Testes Aprovados" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/Licença-MIT-green.svg" alt="Licença MIT" /></a>
</p>

Ponte universal open-source em **.NET 8 (Windows)** para fazer praticamente **qualquer volante DirectInput/USB de PC** — **Kalkan G500**, **Logitech (G29, G920, G923, G27, G25, DFGT, MOMO)**, **Thrustmaster (T150, T300, T248, TMX, T80)**, **PXN (V9, V99, V10)**, **Multilaser / Warrior / Hori** e **volantes USB genéricos** — funcionar com **limite de rotação e trava física por Force Feedback**, **seletor de câmbio H / borboletas** e **botões extras configuráveis** em jogos como **Forza Horizon 3 / 4 / 5**, **Euro Truck Simulator 2 / ATS**, **Assetto Corsa / ACC**, **BeamNG.drive**, **DiRT Rally 2.0 / EA WRC**, **F1** e arcades.

---

## Principais Recursos (v2.1.0)

- **Limite de Rotação Configurável (90° a 1080°) com Trava Física (Hard-Lock FFB):** presets em 1 clique (**270° / 360° / 540° / 720° / 900° / 1080°**) e slider fino. O motor FFB atenua forças do jogo além do limite, aplica até 100% do torque de retenção, reforça o *damper*, faz frenagem preditiva e amortece o rebote — com modos **Hard-Lock**, **Firme**, **Progressiva** e **Desligada**, botão **Testar Trava de Graus** e suporte opcional ao comando Logitech `0xF8 0x81`.
  > *Nota:* em volantes sem pino mecânico variável (como o Kalkan G500), a trava é imposta pelo **torque máximo do motor FFB**.
- **Configuração em 1 Clique & Auto-Detecção:** seletor unificado na tela inicial com opção **Automático** e botão **Auto-Configurar** (detecta o volante físico, aplica o template adequado e escolhe o melhor driver disponível). Opções avançadas ficam recolhidas para manter a interface limpa.
- **Troca de Marchas Direta (Câmbio H / Borboletas / Ambos):** alterne instantaneamente na tela principal ou na **bandeja do sistema**. Em *Somente Borboletas*, as marchas do câmbio H ficam silenciadas para não travar o jogo. Inclui **Auto-embreagem nas borboletas** para jogos em *Manual + Embreagem*.
- **2 Botões Extras do Câmbio + Pass-through + Macros:** slots dedicados `ShifterExtra1` e `ShifterExtra2` mapeados por padrão no Kalkan G500 para **B23 → G29 Btn 22 (Forza OK)** e **B15 → G29 Btn 23 (Forza OK)**, pass-through automático de botões não mapeados e macros opcionais de teclado (`SendInput`).
- **Ajustes Finos & Baixo Consumo:** Força Mínima FFB / Anti-Folga, zonas mortas individuais de acelerador/freio, curva progressiva de freio, hot-path sem alocações por frame e timer de UI pausado quando minimizado na bandeja.
- **7 Templates Prontos & Rigs por Hardware:** cada volante conectado mantém seu próprio perfil salvo (eixos, pedais separados/invertidos/combinados, borboletas, câmbio H, polaridade FFB e botões).

---

## Executáveis de Release (All-in-One vs Lite)

| Versão | Arquivo | Conteúdo | Ideal para |
|---|---|---|---|
| **All-in-One (Offline)** | `WheelBridge.exe` | Runtime .NET 8 + os **4 instaladores oficiais de drivers embutidos** (`ViGEmBus`, `HidHide`, `usbip-win2`, `vJoy`) | Instalação rápida em 1 clique sem internet |
| **Lite (Online)** | `WheelBridge-Lite.exe` | Apenas o aplicativo portátil + runtime .NET 8 (baixa drivers sob demanda) | Download menor para quem já tem os drivers |

> A pasta [`drivers/`](drivers/README.md) mantém apenas os 4 instaladores oficiais individuais (cada um abaixo de 30 MB). Toda release acompanha `SHA256SUMS.txt` para verificação de integridade.

---

## Modelos Virtuais Suportados

| Modelo Simulado | USB VID / PID | Backend | Recursos |
|---|---|---|---|
| **Logitech G29 Driving Force** | `046D:C24F` | USB/IP | 900°, 3 pedais, câmbio H (1–6 + Ré), RPM LEDs, dial +/-/Enter, 2 botões extras (Forza OK), FFB |
| **Logitech G923 Racing Wheel** | `046D:C266` | USB/IP | 900°, 3 pedais, câmbio H (1–6 + Ré), RPM LEDs, dial +/-/Enter, FFB |
| **Logitech G920 Driving Force** | `046D:C262` | USB/IP | 900°, PC/Xbox, 3 pedais, câmbio H, FFB |
| **Logitech G27 Racing Wheel** | `046D:C29B` | USB/IP | 900°, 3 pedais, câmbio H + extras, RPM LEDs, FFB |
| **Logitech G25 Racing Wheel** | `046D:C299` | USB/IP | 900°, 3 pedais, câmbio H, FFB |
| **Logitech Driving Force GT** | `046D:C29A` | USB/IP | 900°, sequencial, dial +/-/Enter/Horn, FFB |
| **Thrustmaster T300RS** | `044F:B66E` | USB/IP | 1080°, HID PID nativo do Windows, FFB completo |
| **Thrustmaster T150** | `044F:B677` | USB/IP | 1080°, HID PID nativo do Windows, FFB completo |
| **Thrustmaster T500RS** | `044F:B65E` | USB/IP | 1080°, HID PID nativo do Windows, FFB completo |
| **Thrustmaster TX** | `044F:B669` | USB/IP | 900°, HID PID nativo do Windows, FFB completo |
| **Volante Universal DirectInput** | `1234:BEAD` | vJoy 2.2.x | 1080°, 32 botões, POV, 12 efeitos FFB |
| **Controle Xbox 360 (Plug & Play)** | `045E:028E` | ViGEmBus | Compatibilidade imediata (câmbio H sequencial + auto-embreagem + rumble → FFB) |

---

## Como Compilar Localmente

```powershell
# 1. Executar suíte de testes unitários (94 testes)
dotnet test WheelBridge.sln -c Release

# 2. Gerar WheelBridge.exe (All-in-One) + WheelBridge-Lite.exe + SHA256SUMS.txt
powershell -ExecutionPolicy Bypass -File .\build-release.ps1 -Both

# 3. Ou gerar apenas All-in-One / apenas Lite
powershell -ExecutionPolicy Bypass -File .\build-release.ps1
powershell -ExecutionPolicy Bypass -File .\build-release.ps1 -Lite

# 4. Diagnosticar drivers e inspecionar volantes DirectInput
dotnet run --project tools\WheelProbe -- --quick
```

---

## Publicando no GitHub (Releases Automáticas)

O workflow [`.github/workflows/ci-release.yml`](.github/workflows/ci-release.yml) roda testes em todo push/PR e publica automaticamente `WheelBridge.exe`, `WheelBridge-Lite.exe` e `SHA256SUMS.txt` na aba **Releases** de duas formas:

1. **1 clique no GitHub (sem terminal):** abra **Actions → Build, Test & Release All-in-One → Run workflow**, informe `release_tag` (ex.: `v2.1.0`), marque `prerelease` se desejar e clique em **Run workflow**.
2. **Via tag Git:**

```powershell
git tag -a v2.1.0 -m "WheelBridge v2.1.0"
git push origin main --tags
```

---

## Importante para Donos de Kalkan G500 (`PID 2355` vs `PID F201`)

- **Modo PC / DirectInput (`VID 11FF / PID 2355`)** *(obrigatório para FFB e câmbio completo)*: 1080°, 7 eixos, 24 botões, POV e **Force Feedback completo (12 efeitos PID)** com `InvertFfb = true`.
- **Modo Gamepad (`VID 11FF / PID F201`)**: apenas 5 eixos, 10 botões e **sem Force Feedback**.

---

## Arquitetura, Contribuição & Licença

- `src/WheelBridge.Core` — perfis, presets, direção/pedais, câmbio H, mapeador universal, descritores USB/HID PID e decodificadores FFB.
- `src/WheelBridge.Infrastructure` — DirectInput, motor FFB (`WheelEffects`), servidor USB/IP, `vJoy`, `ViGEmBus`, `HidHide` e macros de teclado.
- `src/WheelBridge.App` — interface WPF dark, ícone/bandeja Win32 e inicialização com o Windows.
- `tools/WheelProbe` — ferramenta CLI de diagnóstico de hardware e drivers.
- `tests/` — suíte de testes unitários xUnit.

> *Migração automática:* usuários vindos da versão anterior (**KalganBridge**) têm `%AppData%\KalganBridge` e o atalho de inicialização migrados automaticamente para **WheelBridge** no primeiro arranque.

Contribuições são muito bem-vindas! Veja [`CONTRIBUTING.md`](CONTRIBUTING.md), [`CHANGELOG.md`](CHANGELOG.md) e [`SECURITY.md`](SECURITY.md).

Distribuído sob a licença **[MIT](LICENSE)**.
