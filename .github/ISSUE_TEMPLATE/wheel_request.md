---
name: Sugestão de Novo Volante / Jogo
about: Peça suporte ou template pronto para um volante físico ou modelo virtual
title: "[Volante] "
labels: enhancement
---

## Modelo de volante ou jogo
Informe a marca, modelo e se deseja suporte como **volante físico de entrada** ou **volante virtual simulado**.

## Detalhes técnicos (se disponível)
- **VID / PID:** (ex.: `044F:B66E`)
- **Rotação física (graus):** (ex.: `900°`, `1080°`, `270°`)
- **Layout dos pedais:** (separados normais `0→65535`, separados invertidos `65535→0`, ou combinados no eixo Y)
- **Possui embreagem / câmbio H / botões extras no câmbio?**
- **Polaridade do FFB:** (precisa inverter FFB como no Kalkan G500 ou padrão?)

## Saída do `KalganProbe --quick` (recomendado)
```text
Cole aqui a saída de: dotnet run --project tools\KalganProbe -- --quick
```
