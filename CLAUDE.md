# Pimpolho — guia pra quem mexe no código (inclusive o próprio Pimpolho)

O Pimpolho pode pedir mudanças em si mesmo: o agente de código dele (Claude Code
no servidor) recebe o pedido, trabalha numa cópia deste repositório num branch
`pimpolho/<id>`, e o resultado vira um pull request. O CI roda os testes no PR;
só com tudo verde o dono pode mandar aplicar (merge no `main`). Depois do merge,
o CI publica a atualização do app e o servidor do cérebro se atualiza sozinho.

## Estrutura

- `pimpolho-app/` — app Godot 4.7 (GDScript). Cena principal `boot/boot.tscn` ->
  `world/room.tscn`. O corpo e as animações ficam em `pimpolho/pimpolho.gd`
  (Tweens), o comportamento em `pimpolho/life/`, a conversa e os botões em
  `ui/chat.gd`, a conexão com o cérebro em `core/brain/`, o modo ouvinte em
  `audio/listener.gd`.
- `pimpolho-core/` — o cérebro, em C# (.NET 8, ASP.NET). Conversa pelo Claude Code
  da assinatura (`Brain/SubscriptionBrain.cs`: prompt, esquema JSON da resposta),
  ferramentas com portão VERDE/AMARELO/VERMELHO em `Brain/ToolCatalog.cs`, voz em
  `Speech/`, agente de código em `Agent/`. O que o Pimpolho sabe das próprias
  novidades vem de `src/Pimpolho.Core/novidades.md`.
- `docs/protocolo.md` — mensagens entre o app e o Core. Ação nova = linha nova lá.
- `deploy/` — instalação no PC de casa e em VPS. `render.yaml` — servidor na nuvem.

## Regras

- Tudo em português do Brasil: textos, comentários, nomes de teste.
- Mudança pequena e no estilo do que já existe. Comentário explica o porquê.
- **Testes**: app em `pimpolho-app/tests/test_main_node.gd` (rodam com
  `godot --headless --path pimpolho-app res://tests/test_main.tscn`, depois de um
  `--import` se criar `class_name` novo); Core em `pimpolho-core/tests/`
  (`dotnet test` dentro de `pimpolho-core/`). Toda mudança de comportamento ganha teste.
  Se não der pra rodar aqui, o CI roda no pull request: escreva o teste mesmo assim.
- Visual (animação, cor, posição) chega pelo pacote de atualização, sem APK novo.
  **Não** mexa em `pimpolho-app/nativo.txt`, `boot/boot.gd`, `boot/atualizador.gd`,
  `export_presets.cfg` nem nas permissões do Android: isso obriga reinstalar o APK.
- Não mexa em `.github/workflows/`, `render.yaml`, `deploy/`, segredos ou tokens.
- Funcionalidade nova que o dono vai notar: uma linha no topo de
  `pimpolho-core/src/Pimpolho.Core/novidades.md` (data — o que mudou, na voz do Pimpolho).
