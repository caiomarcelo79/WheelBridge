# Changelog

Todas as mudanças relevantes do **WheelBridge** serão documentadas neste arquivo.

## [v2.1.0] — 2026-12-19

### Adicionado
- **Rebrand para WheelBridge:** o projeto, solução, namespaces, executáveis (`WheelBridge.exe` / `WheelBridge-Lite.exe`), ferramenta CLI (`WheelProbe`) e ícone (`assets/wheelbridge.ico`) foram renomeados de *KalganBridge* para **WheelBridge** para refletir o suporte universal a múltiplos volantes, mantendo suporte nativo completo ao **Kalkan G500** (`11FF:2355`). Perfis em `%AppData%\KalganBridge` e o registro de inicialização automática são migrados automaticamente.
- **Identidade visual própria:** novo logotipo (`assets/logo.png`) e ícone multi-resolução Windows (`assets/wheelbridge.ico`) integrados à janela, barra de tarefas, executável e ícone da bandeja do sistema.
- **Limite de rotação configurável (90° a 1080°) com trava física (Hard-Lock FFB):** presets rápidos (`270°`, `360°`, `540°`, `720°`, `900°`, `1080°`), slider fino, seletor do curso físico do volante (padrão atualizado para **1080°** no Kalkan G500) e modos **Hard-Lock**, **Firme**, **Progressiva** e **Desligada**.
- **Motor de end-stop prioritário:** atenua FFB do jogo que empurra além do limite, aplica até 100% do torque de retenção (independente do ganho geral), reforça *damper*, faz frenagem preditiva e amortece o rebote. Inclui teste dedicado **Testar Trava de Graus** e suporte opcional ao comando Logitech `0xF8 0x81`.
- **Configuração simplificada em 1 clique:** seletor unificado na aba principal com opção **Automático** e botão **Auto-Configurar** (detecta o volante físico, aplica o template adequado e escolhe o melhor driver disponível). Opções técnicas recolhidas em **Opções Avançadas**.
- **Novos volantes virtuais suportados:** **Logitech G920** (`046D:C262`), **Thrustmaster T300RS** (`044F:B66E`), **T150** (`044F:B677`), **T500RS** (`044F:B65E`), **TX** (`044F:B669`) e **Volante Universal DirectInput (vJoy 32 botões + FFB)**. Modelos Thrustmaster usam automaticamente `StandardHidPid` para FFB nativo no Windows.
- **Seletor direto de troca de marchas:** botões **Somente Câmbio H**, **Somente Borboletas** e **Ambos** (também no menu da bandeja do sistema), com opção de **Auto-embreagem nas borboletas** (lead de 15 ms).
- **Dois botões extras do câmbio configuráveis:** slots dedicados `ShifterExtra1` e `ShifterExtra2` mapeados por padrão no Kalkan G500 para **B23 → G29 Btn 22 (Forza OK)** e **B15 → G29 Btn 23 (Forza OK)**, além de **pass-through automático** de botões não mapeados e **macros opcionais de teclado (`SendInput`)**.
- **Ajustes extras:** **Força Mínima FFB / Anti-Folga**, zonas mortas individuais de acelerador/freio e **curva progressiva de freio**.
- **Documentação open-source:** `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md` e templates de Issues no GitHub.

### Alterado / Otimizado
- **Hot-path sem alocações por frame:** removidas alocações LINQ/`ToList`/`HashSet`/`INPUT[]` em `UniversalMapper.MapWheel` e `KeyboardMacroOutput.Update` (loop de alta frequência).
- **Interface WPF com baixo uso de CPU:** todos os `SolidColorBrush` dinâmicos agora são pré-alocados e congelados (*frozen*); o timer de UI pausa atualizações visuais quando a janela está minimizada ou oculta na bandeja, e só redesenha abas ativas.
- **Migração automática de perfis (`v1 → v2`):** preserva calibrações anteriores ao atualizar o Kalkan G500 para 1080°, Hard-Lock 100% e os dois botões extras do câmbio.
- **CI/CD & Release:** `build-release.ps1 -Both` agora gera `WheelBridge.exe` (All-in-One), `WheelBridge-Lite.exe` e `SHA256SUMS.txt` sem sobrescrever artefatos; workflow GitHub Actions corrigido com `permissions: contents: write` e notas automáticas de release.
- Removido o duplicado `drivers/drivers.zip` (~42,9 MB), mantendo apenas os 4 instaladores oficiais individuais.

## [v2.0.0]

### Adicionado
- Ponte universal .NET 8 (Windows) com executável único All-in-One contendo runtime .NET 8 e os 4 instaladores oficiais (`ViGEmBus`, `HidHide`, `usbip-win2`, `vJoy`).
- Emulação USB/IP de volantes Logitech (`G29`, `G923`, `G27`, `G25`, `DFGT`), vJoy DirectInput com FFB e controle Xbox 360 via ViGEmBus.
- 7 templates prontos por marca, detecção automática de Rigs por hardware, mapeador interativo de botões, assistente guiado de calibração, troca automática por processo de jogo e bandeja nativa Win32.
