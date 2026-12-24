<div align="center">

<img src="docs/imagens/logo.png" alt="Pulso" width="140" />

<h1>Pulso</h1>

<p>
  <strong>O consumo do Claude Code e do Codex ao vivo, numa cápsula na borda da tela do Windows.</strong>
</p>

<p>
  App nativo para Windows que mostra, em anéis sempre à vista, quanto já foi usado de cada limite (sessão de 5 horas, semana, semana por modelo) e quando ele renova. A leitura do Codex chega no instante em que a resposta termina, direto dos arquivos de sessão; a do Claude combina a leitura exata do servidor com uma estimativa local que se move a cada resposta. Leve, sem navegador embutido e sem gravar nenhuma credencial.
</p>

<p>
  Uma versão melhorada do <a href="https://github.com/vinzdg/codenotch">Codenotch</a>, refeita como app nativo do Windows. <a href="#créditos">Créditos e licença</a>.
</p>

<br/>

<p>
  <a href="https://learn.microsoft.com/dotnet/csharp/"><img src="https://cdn.jsdelivr.net/gh/devicons/devicon/icons/csharp/csharp-original.svg" height="50" alt="c# logo" /></a>
  <img width="12" />
  <a href="https://dotnet.microsoft.com/download/dotnet-framework/net48"><img src="https://cdn.jsdelivr.net/gh/devicons/devicon/icons/dot-net/dot-net-original.svg" height="50" alt=".net logo" /></a>
  <img width="12" />
  <a href="https://learn.microsoft.com/windows/win32/"><img src="https://cdn.jsdelivr.net/gh/devicons/devicon/icons/windows11/windows11-original.svg" height="50" alt="windows logo" /></a>
</p>

<br/>

<p>
  <img alt="Windows 10 e 11" src="https://img.shields.io/badge/Windows-10_|_11-0078D4?style=for-the-badge" />
  <img alt=".NET Framework 4.8" src="https://img.shields.io/badge/.NET_Framework-4.8-512BD4?style=for-the-badge" />
  <img alt="Versão 1.7.5" src="https://img.shields.io/badge/Vers%C3%A3o-1.7.5-00c46a?style=for-the-badge" />
</p>

<br/>

<a href="https://github.com/LucasDias777/Pulso/releases/latest/download/Pulso.exe"><img alt="Instalar Pulso" src="https://img.shields.io/badge/INSTALAR_PULSO-0078D4?style=for-the-badge&logo=windows&logoColor=white" width="280" /></a>

<br/><br/>

<table>
  <tr>
    <td align="center"><img src="docs/imagens/cartao-claude.png" alt="Cartão do Claude ao passar o cursor" width="340" /></td>
    <td align="center"><img src="docs/imagens/cartao-codex.png" alt="Cartão do Codex ao passar o cursor" width="340" /></td>
  </tr>
  <tr>
    <td align="center"><sub>Cursor sobre o anel do Claude</sub></td>
    <td align="center"><sub>Cursor sobre o anel do Codex</sub></td>
  </tr>
</table>

</div>

---

## Sumário

- [O que o Pulso faz](#o-que-o-pulso-faz)
- [Provedores suportados](#provedores-suportados)
- [Como a leitura funciona](#como-a-leitura-funciona)
- [Tecnologias](#tecnologias)
- [Privacidade e segurança](#privacidade-e-segurança)
- [Leveza](#leveza)
- [Instalação](#instalação)
- [Configurações](#configurações)
- [Créditos](#créditos)

## O que o Pulso faz

| Recurso | Como funciona |
|---|---|
| **Anéis ao vivo** | Um anel por provedor na borda da tela, com o % do limite principal e a cor passando de verde a amarelo e vermelho. O `~` antes do número indica que ele inclui a estimativa local |
| **Cartão ao passar o cursor** | Cada limite com percentual, horário de renovação, ritmo e projeção, o uso por projeto e as sessões ativas; clicar numa sessão traz a janela dela para a frente |
| **Indicador de atividade** | Arco girando enquanto o agente trabalha, círculo pulsando quando ele espera você |
| **Relatórios** | Tokens e custo do dia, da semana ou do mês por provedor, modelo e projeto, guardados por 13 meses e exportados em CSV ou numa página A4 para PDF |
| **Avisos** | Cartão com som quando um limite renova ou chega a 80%, 95% e 100%, quando uma sessão termina ou espera você e quando sai versão nova |
| **Limites de uso** | O Claude Code e o Codex param sozinhos quando a sessão de 5 horas ou a semana chega no % que você escolher, em todas as pastas ou só em algumas; a bandeja libera por 1 hora numa emergência |
| **Quatro estilos** | Cápsula (um anel por provedor), Vidro (medidores com o número no meio), Órbita (meio disco com uma fatia por provedor) e Placar (o número numa lâmina que vira), todos com as mesmas cores e opções |
| **Exibição** | Sempre aberta, recolhida ou só na bandeja, em qualquer borda e monitor; some em tela cheia, e `Win + Y` mostra ou oculta |
| **Três idiomas** | Português, inglês e espanhol |

<div align="center">
  <img src="docs/imagens/estilos.png" alt="Os quatro estilos: Cápsula, Vidro, Órbita e Placar" width="620" />
  <br/>
  <sub>Os quatro estilos na borda direita: Cápsula, Vidro, Órbita e Placar</sub>
</div>

## Provedores suportados

Claude e Codex vêm ligados; os outros se ativam na aba **Contas**.

| Provedor | De onde vem o número |
|---|---|
| **Claude Code** | Leitura exata do servidor da Anthropic com o login do próprio Claude Code, mais a estimativa ao vivo pelos tokens de cada resposta. Acha sozinho o do Windows e o do WSL (terminal do Ubuntu, VS Code em WSL) e soma os dois |
| **Codex** | Os arquivos de sessão do Codex, com o consumo exato a cada resposta |
| **Copilot, Cursor, Grok, z.ai, OpenCode e Antigravity** | O login ou a chave que cada ferramenta já guarda e a API de uso dela |
| **API Anthropic (créditos)** | O custo de cada tarefa paga pela chave da API, somado no ciclo do crédito |

**Créditos de API da Anthropic.** Os planos Max e Ultra dão um crédito mensal de API que o Claude Code interativo não usa. Ponha a chave em **Configurações › Contas › API Anthropic › Configurar…**: o Pulso a confere, guarda cifrada só para o seu usuário e instala o atalho `claude-credito`, que roda o Claude Code pagando pela chave (`claude-credito "revise este arquivo" -Custo`), só com leitura e com teto de gasto (US$ 5 por padrão). O gasto aparece no anel da API e na aba **API** dos Relatórios.

## Como a leitura funciona

```mermaid
flowchart LR
    subgraph PC["Seu computador"]
        subgraph Locais["Arquivos que as próprias ferramentas gravam"]
            Rollout["~/.codex/sessions<br/>consumo exato do Codex a cada resposta"]
            Transcritos["~/.claude/projects<br/>tokens de cada resposta do Claude"]
            Sessoes["~/.claude/sessions<br/>sessões trabalhando ou esperando"]
            Credenciais["Logins já salvos pelas ferramentas<br/>lidos na hora, nunca gravados"]
            Credito["~/.claude-credito<br/>custo de cada tarefa paga pela chave da API"]
        end
        Pulso["Pulso.exe<br/>cápsula, bandeja e avisos"]
        Dados["%APPDATA%/Pulso<br/>config, estado, índice de custo,<br/>livro de consumo e log"]
    end

    subgraph Servidores["Servidores oficiais"]
        Anthropic["Anthropic<br/>uso exato do Claude"]
        OpenAI["ChatGPT<br/>uso do Codex (reserva)"]
        Outros["Copilot, Cursor, Grok,<br/>z.ai, OpenCode, Antigravity"]
    end

    Rollout -->|na hora| Pulso
    Transcritos -->|estimativa ao vivo| Pulso
    Sessoes -->|atividade| Pulso
    Credenciais --> Pulso
    Credito -->|a cada minuto| Pulso
    Pulso -->|a cada 5 a 15 min| Anthropic
    Pulso -->|só com o Codex parado| OpenAI
    Pulso -->|a cada 5 min, se ativado| Outros
    Pulso <--> Dados
```

O Codex chega na hora, 0,1 a 0,2 s depois de cada resposta. O Claude é lido no servidor a cada 5 min em uso e 15 min parado (clicar no anel pede uma leitura nova); entre uma leitura e outra, o Pulso estima pelo custo dos tokens gravados neste computador, mostra o número com `~` e o corrige na leitura seguinte.

## Tecnologias

C# 5 sobre o .NET Framework 4.8 que já vem no Windows, compilado pelo `csc.exe` do próprio sistema, sem nenhum pacote externo. Windows Forms e GDI+ desenham a cápsula e os cartões, o DirectWrite cuida do texto e o Win32 da transparência, do atalho global e do DPI por monitor. O código fica em `src/` (`Core`, `Sources` e `Ui`); `build.cmd` compila e `instalar.cmd` compila e instala.

## Privacidade e segurança

- Lê só os logins que cada ferramenta já mantém, na hora da consulta, e fala apenas com o servidor oficial dela; nenhuma credencial é gravada.
- A chave da API, se você a puser, fica cifrada pelo Windows só para o seu usuário e nunca aparece na tela nem no log.
- Em `%APPDATA%\Pulso` ficam suas escolhas, as leituras e a contagem de tokens, nunca o conteúdo das conversas.
- A atualização só troca o exe se o tamanho e o SHA-256 conferirem com a Release publicada.
- A barra de status e os limites são opcionais: gravam no `settings.json` do Claude Code (o do Windows e o do WSL) e no `hooks.json` do Codex com backup, e desligar desfaz.

## Leveza

Medido com o Pulso aberto, o Claude trabalhando e o indicador de atividade animando:

| | Pulso |
|---|---|
| Memória em uso | ~60 MB (40 a 50 MB próprios) |
| CPU | ~0,5% |
| Programa no disco | 790 KB |
| Dados salvos | ~0,8 MB |

## Instalação

Windows 10 ou 11, só para o seu usuário, sem permissão de administrador.

1. Clique em **[Instalar Pulso](https://github.com/LucasDias777/Pulso/releases/latest/download/Pulso.exe)** e abra o `Pulso.exe`. Se o Windows avisar que protegeu o computador (o exe não tem assinatura digital), clique em **Mais informações** › **Executar assim mesmo**.
2. Escolha os atalhos e clique em **Instalar**. O Pulso entra em Aplicativos do Windows e fica com o ícone na bandeja.

**Atualização:** o Pulso procura versão nova nas [Releases](https://github.com/LucasDias777/Pulso/releases) sozinho e avisa com um cartão; **Instalar agora** baixa, confere o SHA-256 e reabre na versão nova, com as configurações e o histórico. **Desinstalação:** por Aplicativos do Windows ou em Configurações › Geral › **Desinstalar…**, que desfaz também a barra de status e os limites. Para compilar você mesmo, clone o repositório e rode `instalar.cmd`.

## Configurações

Abrem pela engrenagem na orelha de baixo da cápsula, pelo botão direito nela ou abrindo o Pulso de novo pelo Menu Iniciar.

<table>
  <tr>
    <td align="center"><img src="docs/imagens/configuracoes-contas.png" alt="Aba Contas" width="260" /></td>
    <td align="center"><img src="docs/imagens/configuracoes-aparencia.png" alt="Aba Aparência" width="260" /></td>
    <td align="center"><img src="docs/imagens/configuracoes-geral.png" alt="Aba Geral" width="260" /></td>
  </tr>
  <tr>
    <td align="center"><sub>Contas</sub></td>
    <td align="center"><sub>Aparência</sub></td>
    <td align="center"><sub>Geral</sub></td>
  </tr>
</table>

| Aba | O que dá para ajustar |
|---|---|
| **Contas** | Quais provedores têm anel, a estimativa do Claude, a barra de status do Claude Code e os créditos de API |
| **Aparência** | Estilo, exibição, tamanho, tema, borda, monitor e as cores dos limites |
| **Geral** | Idioma, início com o Windows, atalho global, avisos, atualizações e desinstalar |
| **Limites** | As regras de parada do Claude Code e do Codex, por pasta, com o % da sessão e da semana |
| **Relatórios** | Visão geral, Gráficos e API, com o botão **Exportar** |

## Créditos

O Pulso é uma versão melhorada do **[Codenotch](https://github.com/vinzdg/codenotch)**, criado por Vinz. O design da cápsula, dos cartões e das Configurações e a leitura de cada provedor partem dele, refeitos em C# como app nativo do Windows, com mudanças e recursos próprios.

O Codenotch é distribuído sob a licença MIT, reproduzida abaixo como ela pede:

```text
MIT License

Copyright (c) 2026 Vinz

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
