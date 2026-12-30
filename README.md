<img src="src/Madcast.App/Assets/madcast.png" width="128" alt="Logo do Madcast: rosto de um homem-hiena em pixel art">

# Madcast

Aplicativo nativo de Windows para jogar RPG de mesa online: chat com dados, fichas, status, turnos e som controlado pelo mestre. Feito em C# com .NET 10 e WPF.

É um **projeto de estudo, sem fins comerciais**, em estágio de protótipo.

![Mesa vista pelo mestre, com biblioteca, som, chat com rolagens, participantes e turnos](docs/images/room.png)

## Inspiração e créditos

O Madcast é inspirado no [**Firecast**](https://firecast.app/pt_br/), do Grupo RRPG Firecast, um programa brasileiro para jogar RPG de mesa online. Se você procura uma ferramenta completa, use o original.

Este projeto é independente: não tem vínculo com o Grupo RRPG Firecast nem aprovação dele. Não usa código, imagens ou servidores do Firecast e não se conecta às mesas dele. O nome e a marca Firecast pertencem aos seus donos. As funções foram estudadas pelo uso do programa e pela [documentação e API públicas de plugins](https://github.com/rrpgfirecast/firecast).

O logo foi desenhado para este projeto, inspirado em uma ilustração de [Francis Brunet](https://francisbrunet.com).

## O que já funciona

- **Mesa:** o mestre abre a mesa no próprio computador e os jogadores entram por endereço e senha.
- **Papéis:** mestre, jogador e espectador, com voz, silêncio, chat moderado e remoção.
- **Chat:** fala, ação, narração, NPC, mensagem privada, rolagens públicas e secretas, histórico salvo.
- **Biblioteca e fichas:** pastas, personagens e anotações, com dono e visibilidade. Há uma ficha genérica e uma d20 simples, com rolagem direto do campo.
- **Status:** barras e linha de status por jogador.
- **Turnos:** iniciativa, rodadas, efeitos com duração e atores ocultos dos jogadores.
- **Som:** o mestre toca músicas e efeitos (MP3, WAV, M4A) para todos; cada um ajusta o próprio volume.
- **Aparência:** temas claro, escuro ou igual ao Windows. No Windows 11 22H2 ou mais novo, o fundo da janela, o cabeçalho e a barra de envio são translúcidos; no Windows 10, com a transparência desligada ou em alto contraste, ficam sólidos.
- **Acessibilidade:** alto contraste com as cores escolhidas no Windows e controles com nome para o Narrador. Pelo teclado, Tab percorre a tela, as setas redimensionam os painéis (com o divisor em foco) e Shift+F10 abre o menu de um item da biblioteca. Ainda não há teste completo com leitor de tela.

Ainda não há mapa de combate, conversa por voz, macros, YouTube, lista pública de mesas nem painéis arrastáveis.

## Telas

| Tela inicial | Ficha d20 |
| :---: | :---: |
| <img src="docs/images/home.png" width="420" alt="Tela inicial, com opções para mestrar ou entrar em uma mesa"> | <img src="docs/images/sheet.png" width="420" alt="Ficha d20 preenchida, com atributos, ataques e botões de rolagem"> |

| Turnos | Som |
| :---: | :---: |
| <img src="docs/images/combat.png" width="300" alt="Painel de turnos do mestre, com iniciativas, efeitos e um ator oculto dos jogadores"> | <img src="docs/images/sound.png" width="300" alt="Painel de som do mestre, com músicas, efeitos e volumes"> |

## Como rodar

Requer Windows 10 ou 11 e o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Madcast.App
```

Para testar sozinho, abra um segundo jogador, com dados separados, e entre em `127.0.0.1:7777` (só neste computador o código da mesa é dispensado):

```powershell
dotnet run --project src/Madcast.App --no-build -- --profile jogador
```

Testes:

```powershell
dotnet test
```

## Comandos do chat

| Comando | O que faz |
| --- | --- |
| `/r 2d6+3 texto` | Rola dados. Aceita `d20`, `4d6kh3` (mantém os 3 maiores), `2d20kl1` (mantém o menor), `1d%`, `+ - * /` e parênteses |
| `/rs 1d20` | Rolagem secreta, só você e o mestre veem |
| `/me texto` | Descreve uma ação |
| `/w nick texto` | Mensagem privada. Use aspas se o nick tiver espaço |
| `/barra vida -5` | Altera a sua barra: `+5` soma, `-5` subtrai, `=5` define |
| `/n texto` | Narração (mestre) |
| `/npc "Nome" texto` | Fala como NPC (mestre) |
| `/turno` | Próximo turno (mestre) |
| `/ajuda` | Mostra a lista |

## Jogar com outras pessoas

1. O mestre marca **Aceitar jogadores de outros computadores**, define uma senha e abre a mesa. O Windows pode pedir para liberar o Madcast no firewall.
2. Os jogadores entram com o endereço completo mostrado no topo da mesa, como `192.168.0.10:7777#ABCD-EFGH-JKMN-PQRS`.

O código depois do `#` identifica a mesa e não muda. Com ele, o app confirma que está falando com a mesa certa. Envie o endereço por um canal em que você confie.

Isso funciona direto na mesma rede. Pela internet, use uma VPN como o [Tailscale](https://tailscale.com/) e troque só o IP do endereço pelo dela, mantendo o código.

> **Atenção:** a conexão é cifrada, mas o app é um protótipo e não passou por auditoria independente. Prefira uma VPN a abrir a porta do roteador e não reutilize senhas importantes. A chave da mesa fica no banco dela: quem copiar essa pasta pode se passar pela mesa.

## Como o código está organizado

| Projeto | Responsabilidade |
| --- | --- |
| `src/Madcast.Core` | Regras sem dependência de tela ou rede: dados, comandos, fichas, combate e contratos |
| `src/Madcast.Server` | Mesa: permissões, SignalR, áudio por HTTP e SQLite |
| `src/Madcast.App` | App WPF (MVVM), reprodução de som e cliente de rede |
| `tests/Madcast.Tests` | Testes de regras, permissões, servidor real, mixagem e view models |

O servidor roda dentro do app do mestre, mas é um projeto separado para poder ser hospedado à parte no futuro. Toda permissão é decidida nele (`RoomService`); o app só esconde botões.

A conexão usa TLS com um certificado próprio de cada mesa, reconhecido pelo código do endereço, e não por uma autoridade. Cada computador tem um segredo que nunca sai dele: a mesa recebe só uma identidade derivada desse segredo e da chave que ela provou ter, então o dono de uma mesa não consegue se passar por você em outra. Tentativas de senha são limitadas por endereço.

Rolar pela ficha de um personagem escondido não revela o nome dele: se for o mestre, só ele e o dono da ficha veem a rolagem; se for um jogador, todos veem, mas sem o nome.

Para criar outro sistema de ficha, adicione um `SheetTemplate` em `src/Madcast.Core/Sheets/SheetTemplate.cs`. A tela é montada a partir dele.

Os dados ficam em `%APPDATA%\Madcast`.

## Licença

[MIT](LICENSE). A licença cobre apenas o código deste repositório.
