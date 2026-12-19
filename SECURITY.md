# Política de Segurança

## Reportando Vulnerabilidades

Se você encontrar algum problema de segurança no **KalganBridge** (por exemplo, validação de pacotes no servidor TCP USB/IP local, extração de instaladores embutidos ou comandos elevados), **não abra uma issue pública com detalhes exploráveis**.

Prefira usar **GitHub Security Advisories** (aba *Security → Report a vulnerability*) ou entre em contato diretamente com o mantenedor do repositório.

## Escopo e Transparência

- **Servidor USB/IP local:** o servidor embutido escuta exclusivamente em loopback (`127.0.0.1:3240`) para comunicação local com o driver `usbip-win2`.
- **Drivers de terceiros:** os 4 instaladores presentes em `drivers\` e embutidos na versão *All-in-One* (`ViGEmBus`, `HidHide`, `usbip-win2` e `vJoy`) são redistribuições intactas dos releases oficiais assinados de seus respectivos autores. Consulte [`drivers/README.md`](drivers/README.md) para os links oficiais.
- **Permissão de Administrador (UAC):** o aplicativo solicita elevação somente ao instalar drivers virtuais, reconfigurar o `vJoy` (`vJoyConfig.exe`) ou alternar o *cloak* do `HidHide`.
- **Integridade de downloads:** toda release oficial publica `SHA256SUMS.txt` para verificação dos executáveis `KalganBridge.exe` e `KalganBridge-Lite.exe`.
