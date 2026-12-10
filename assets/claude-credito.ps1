# pulso-atalho: 3
<#
  claude-credito: roda o Claude Code em modo nao interativo (claude -p) pagando com os creditos
  de API da conta (a chave), e nao com o limite da assinatura.

  Este arquivo e instalado e atualizado pelo Pulso (Configuracoes > Contas > API Anthropic). A linha
  "pulso-atalho" acima diz a versao: mudancas feitas aqui a mao somem na proxima atualizacao.

  Uso (no PowerShell):
    claude-credito "sua pergunta"
    Get-Content .\arquivo.ts | claude-credito "explique este arquivo"
    git diff | claude-credito "revise esta mudanca"
    claude-credito "pergunta" -Modelo claude-haiku-5-5 -Esforco low   (modelo e esforco desta vez)
    claude-credito "pergunta" -Teto 2                                 (para sozinho se passar de US$ 2)
    claude-credito "pergunta" -Custo                                  (mostra custo e tokens)
    claude-credito -Arquivo .\pedido.md -Custo                        (pedido longo num arquivo)
    claude-credito -Modelos            (modelos que a chave pode usar, lidos da API)
    claude-credito -Padrao             (mostra o padrao salvo)
    claude-credito -SalvarPadrao -Modelo claude-opus-5-5 -Esforco high -Teto 5
    claude-credito -Total              (soma do que ja gastou no ciclo)

  Esforco: low, medium, high, xhigh ou max. Sem -Esforco vale o padrao salvo; sem padrao, o do
  proprio modelo. Teto: sem -Teto vale o padrao salvo; sem padrao, US$ 5 por tarefa.

  Por seguranca roda SO COM LEITURA (le e busca arquivos, nao edita nem roda comandos) e sem os
  servidores MCP: sem isso ele herdaria todas as permissoes do settings.json, ate git push.
  -PodeEditar libera editar arquivos (comandos continuam bloqueados).
  -Web libera pesquisar e ler paginas na web (WebSearch e WebFetch), so nesta tarefa.

  A chave fica em ~/.claude-credito/chave.bin, cifrada pelo Windows (DPAPI) para o seu usuario: so
  abre nesta conta deste computador. Ela e posta ali pelo Pulso e so existe em claro enquanto o
  comando roda: nada de ANTHROPIC_API_KEY fixa no computador, senao o Claude Code interativo
  passaria a usar a chave no lugar da assinatura. Cada uso vai para ~/.claude-credito/uso.csv, e o
  id da sessao de cada tarefa vai para ~/.claude-credito/sessoes.txt (o Pulso tira essas sessoes da
  conta da assinatura).
#>
param(
  [Parameter(Position = 0)][string]$Pedido,
  [string]$Modelo,
  [ValidateSet('low', 'medium', 'high', 'xhigh', 'max')][string]$Esforco,
  [double]$Teto,
  [string]$Arquivo,
  [switch]$PodeEditar,
  [switch]$Web,
  [switch]$Custo,
  [switch]$Total,
  [switch]$Modelos,
  [switch]$Padrao,
  [switch]$SalvarPadrao,
  [switch]$LimparPadrao,
  [switch]$Ciclo,
  [double]$Credito,
  [int]$DiaRenovacao
)
$ErrorActionPreference = 'Stop'
$pasta = Join-Path $HOME '.claude-credito'
$registro = Join-Path $pasta 'uso.csv'
$arquivoDoPadrao = Join-Path $pasta 'padrao.json'
$invariante = [Globalization.CultureInfo]::InvariantCulture

function Ler-Chave {
  # 1. O cofre do Pulso: cifrado pelo Windows para este usuario.
  $cofre = Join-Path $pasta 'chave.bin'
  if (Test-Path $cofre) {
    try { Add-Type -AssemblyName System.Security -ErrorAction Stop } catch { }
    $sal = [Text.Encoding]::UTF8.GetBytes('Pulso/claude-credito/v1')
    try {
      $claro = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($cofre), $sal, 'CurrentUser')
    }
    catch { throw 'A chave guardada nao abre nesta conta do Windows. Ponha a chave de novo no Pulso (Configuracoes > Contas > API Anthropic).' }
    $k = [Text.Encoding]::UTF8.GetString($claro).Trim()
    if ($k.StartsWith('sk-ant-')) { return $k }
    throw 'O cofre nao tem uma chave da Anthropic. Ponha a chave de novo no Pulso.'
  }
  # 2. O arquivo de texto de antes do cofre, para quem ja usava o atalho.
  $arquivoDaChave = Join-Path $HOME '.secrets\anthropic.key'
  if (Test-Path $arquivoDaChave) {
    $k = (Get-Content $arquivoDaChave -Raw).Trim()
    if ($k.StartsWith('sk-ant-')) { return $k }
    throw 'O arquivo da chave nao tem uma chave da Anthropic.'
  }
  throw 'Chave nao configurada. Abra o Pulso: Configuracoes > Contas > API Anthropic > Configurar.'
}

function Achar-Claude {
  # A extensao do VS Code traz o claude.exe dentro dela: vale a versao instalada mais nova.
  $daExtensao = Get-ChildItem "$HOME\.vscode\extensions\anthropic.claude-code-*\resources\native-binary\claude.exe" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
  if ($daExtensao) { return $daExtensao.FullName }
  # Sem a extensao, o comando claude do terminal.
  $doTerminal = Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($doTerminal) { return $doTerminal.Source }
  throw 'Claude Code nao encontrado: instale a extensao dele no VS Code ou o comando claude.'
}

function Ler-Padrao {
  if (Test-Path $arquivoDoPadrao) { return Get-Content $arquivoDoPadrao -Raw -Encoding UTF8 | ConvertFrom-Json }
  return $null
}

# --- Padrao -------------------------------------------------------------------------------
if ($LimparPadrao) {
  Remove-Item $arquivoDoPadrao -ErrorAction SilentlyContinue
  Write-Host 'Padrao apagado: volta a valer claude-sonnet-5-5, esforco do modelo e teto de US$ 5.'
  return
}
$salvo = Ler-Padrao
if ($SalvarPadrao) {
  $novo = [ordered]@{
    modelo  = if ($Modelo) { $Modelo } elseif ($salvo) { $salvo.modelo } else { 'claude-sonnet-5-5' }
    esforco = if ($Esforco) { $Esforco } elseif ($salvo) { $salvo.esforco } else { '' }
    teto    = if ($PSBoundParameters.ContainsKey('Teto')) { $Teto } elseif ($salvo) { [double]$salvo.teto } else { 5 }
  }
  New-Item -ItemType Directory -Force $pasta | Out-Null
  ($novo | ConvertTo-Json) | Set-Content $arquivoDoPadrao -Encoding UTF8
  Write-Host ('Padrao salvo: {0} | esforco {1} | teto US$ {2}' -f $novo.modelo, $(if ($novo.esforco) { $novo.esforco } else { 'o do modelo' }), $novo.teto)
  $salvo = Ler-Padrao
  if (-not $Pedido -and -not $Arquivo) { return }
}
if ($Padrao) {
  if ($salvo) { Write-Host ('Padrao salvo: {0} | esforco {1} | teto US$ {2}' -f $salvo.modelo, $(if ($salvo.esforco) { $salvo.esforco } else { 'o do modelo' }), $salvo.teto) }
  else { Write-Host 'Nenhum padrao salvo: vale claude-sonnet-5-5, esforco do modelo e teto de US$ 5.' }
  return
}

# --- Modelos disponiveis, lidos da API --------------------------------------------------------
if ($Modelos) {
  $k = Ler-Chave
  try {
    $resp = Invoke-RestMethod -Uri 'https://api.anthropic.com/v1/models?limit=100' -Headers @{ 'x-api-key' = $k; 'anthropic-version' = '2023-06-01' }
  }
  finally { $k = $null }
  $resp.data | ForEach-Object {
    $contexto = if ($_.max_input_tokens) { '{0:N0} tokens' -f $_.max_input_tokens } else { '' }
    Write-Host ('{0,-24} {1,-22} {2}' -f $_.id, $_.display_name, $contexto)
  }
  return
}

# --- Ciclo do credito (o Pulso le e grava o mesmo arquivo) --------------------------------------
# config.json: o dia do mes em que o credito renova; credito_usd, o valor por ciclo quando dado a mao; e plano e
# credito_do_plano_usd, publicados pelo Pulso (quem sabe o plano e ele: este atalho nao le a credencial do Claude Code).
# O valor vale nesta ordem: o dado a mao, o do plano e, sem nenhum dos dois, 100. O Pulso e este atalho gravam o mesmo
# arquivo, e cada um troca so os proprios campos.
$arquivoDoCiclo = Join-Path $pasta 'config.json'
$cicloSalvo = if (Test-Path $arquivoDoCiclo) { Get-Content $arquivoDoCiclo -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }
$diaDaRenovacao = if ($cicloSalvo -and $cicloSalvo.dia_da_renovacao) { [int]$cicloSalvo.dia_da_renovacao } else { 1 }
# Credito do plano 0 = plano sem credito de API (Pro, Free): sem valor dado a mao, nao ha de quanto medir ($null).
$valorDoCredito = 100
$origemDoCredito = 'valor padrao: abra o Pulso para detectar o plano'
if ($cicloSalvo -and $null -ne $cicloSalvo.credito_do_plano_usd) {
  if ([double]$cicloSalvo.credito_do_plano_usd -gt 0) {
    $valorDoCredito = [double]$cicloSalvo.credito_do_plano_usd
    $origemDoCredito = if ($cicloSalvo.plano) { 'plano {0}, detectado pelo Pulso' -f $cicloSalvo.plano } else { 'do plano, detectado pelo Pulso' }
  }
  else {
    $valorDoCredito = $null
    $origemDoCredito = 'o plano {0} nao tem credito de API: informe o valor com -Ciclo -Credito' -f $cicloSalvo.plano
  }
}
if ($cicloSalvo -and $cicloSalvo.credito_usd) { $valorDoCredito = [double]$cicloSalvo.credito_usd; $origemDoCredito = 'informado por voce' }
# "US$ 200" e "US$ 104,17": casas decimais so quando o valor tem
function Dolares([double]$v) { if ($v -eq [Math]::Floor($v)) { 'US$ {0:N0}' -f $v } else { 'US$ {0:N2}' -f $v } }
if ($Ciclo) {
  if ($PSBoundParameters.ContainsKey('Credito')) { $valorDoCredito = $Credito; $origemDoCredito = 'informado por voce' }
  if ($PSBoundParameters.ContainsKey('DiaRenovacao')) {
    if ($DiaRenovacao -lt 1 -or $DiaRenovacao -gt 31) { throw 'O dia da renovacao vai de 1 a 31.' }
    $diaDaRenovacao = $DiaRenovacao
  }
  New-Item -ItemType Directory -Force $pasta | Out-Null
  # Regrava so os proprios campos (o dia e o valor dado a mao): o plano publicado pelo Pulso fica no arquivo.
  $novoCiclo = [ordered]@{}
  if ($cicloSalvo) { foreach ($campo in $cicloSalvo.PSObject.Properties) { $novoCiclo[$campo.Name] = $campo.Value } }
  $novoCiclo['dia_da_renovacao'] = $diaDaRenovacao
  if ($PSBoundParameters.ContainsKey('Credito')) { $novoCiclo['credito_usd'] = $Credito }
  ($novoCiclo | ConvertTo-Json) | Set-Content $arquivoDoCiclo -Encoding UTF8
  if ($null -eq $valorDoCredito) { Write-Host ('Ciclo: sem credito definido ({0}), renova todo dia {1}.' -f $origemDoCredito, $diaDaRenovacao) }
  else { Write-Host ('Ciclo: {0} de credito ({1}), renova todo dia {2}.' -f (Dolares $valorDoCredito), $origemDoCredito, $diaDaRenovacao) }
  if (-not $Total) { return }
}

# --- Total gasto -------------------------------------------------------------------------------
if ($Total) {
  if (-not (Test-Path $registro)) { Write-Host 'Nenhum uso registrado ainda.'; return }
  # O dia vai de 1 a 31; no mes sem esse dia, vale o ultimo dia do mes (a mesma conta do Pulso).
  $agora = Get-Date
  $mes = New-Object DateTime ($agora.Year, $agora.Month, 1)
  $noMes = { param($m) $m.AddDays([Math]::Min($diaDaRenovacao, [DateTime]::DaysInMonth($m.Year, $m.Month)) - 1) }
  $inicio = & $noMes $mes
  if ($agora -lt $inicio) { $mes = $mes.AddMonths(-1); $inicio = & $noMes $mes }
  $fim = & $noMes ($mes.AddMonths(1))
  # @(...): com uma linha so, o Import-Csv devolve um objeto e o .Count viria vazio.
  $linhas = @(Import-Csv $registro | Where-Object {
      $q = [datetime]::ParseExact($_.quando, 'yyyy-MM-dd HH:mm:ss', $invariante)
      $q -ge $inicio -and $q -lt $fim
    })
  $soma = [double]($linhas | Measure-Object -Property custo_usd -Sum).Sum
  if ($null -eq $valorDoCredito) { Write-Host ('Ciclo de {0:dd/MM} a {1:dd/MM}: {2} tarefa(s), US$ {3:N4} gastos ({4}).' -f $inicio, $fim, $linhas.Count, $soma, $origemDoCredito) }
  else { Write-Host ('Ciclo de {0:dd/MM} a {1:dd/MM}: {2} tarefa(s), US$ {3:N4} de {4} ({5}); sobram US$ {6:N2}.' -f $inicio, $fim, $linhas.Count, $soma, (Dolares $valorDoCredito), $origemDoCredito, [Math]::Max([double]0, $valorDoCredito - $soma)) }
  $linhas | Group-Object modelo | ForEach-Object {
    Write-Host ('  {0}: {1} tarefa(s), US$ {2:N4}' -f $_.Name, $_.Count, (($_.Group | Measure-Object custo_usd -Sum).Sum))
  }
  return
}

# --- O pedido ------------------------------------------------------------------------------------
if ($Arquivo) {
  if (-not (Test-Path $Arquivo)) { throw "Arquivo do pedido nao encontrado: $Arquivo" }
  # O pedido vai pela entrada padrao: a linha de comando do Windows nao aguenta texto longo.
  $textoDoArquivo = Get-Content $Arquivo -Raw -Encoding UTF8
  if (-not $Pedido) { $Pedido = 'Siga o pedido completo que veio pela entrada padrao.' }
}
if (-not $Pedido) { throw 'Escreva o pedido entre aspas: claude-credito "sua pergunta"' }

# Modelo, esforco e teto: o desta vez, senao o padrao salvo, senao o de fabrica.
if (-not $Modelo) { $Modelo = if ($salvo -and $salvo.modelo) { $salvo.modelo } else { 'claude-sonnet-5-5' } }
if (-not $Esforco -and $salvo -and $salvo.esforco) { $Esforco = $salvo.esforco }
if (-not $PSBoundParameters.ContainsKey('Teto')) { $Teto = if ($salvo) { [double]$salvo.teto } else { 5 } }

$chave = Ler-Chave
$claude = Achar-Claude

# Acentos certos na ida (pipe) e na volta.
$OutputEncoding = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

# Com -Arquivo o pipe nao e lido: chamado de outro programa, a entrada padrao pode ficar aberta
# e o $input esperaria para sempre.
if ($textoDoArquivo) { $entrada = @($textoDoArquivo) }
else { $entrada = @($input) }

# Marcas de "rodando dentro do Claude Code / da IDE" ficam de fora: este uso e um script seu.
$variaveis = 'ANTHROPIC_API_KEY', 'ANTHROPIC_AUTH_TOKEN', 'CLAUDECODE', 'CLAUDE_CODE_ENTRYPOINT', 'CLAUDE_CODE_SSE_PORT', 'ENABLE_IDE_INTEGRATION', 'CLAUDE_CODE_EFFORT_LEVEL'
$antes = @{}
foreach ($v in $variaveis) { $antes[$v] = [Environment]::GetEnvironmentVariable($v, 'Process') }
# Aviso de "rodando" para o Pulso animar o anel da API; sai no finally, e o Pulso ignora o de um PID morto.
$arquivoRodando = Join-Path $pasta 'rodando.json'
New-Item -ItemType Directory -Force $pasta | Out-Null
# A sessao do Claude Code ganha um id escolhido aqui e anotado em sessoes.txt ANTES de abrir o Claude: o transcrito
# dela vai para ~/.claude/projects como qualquer outro, e o Pulso pula os ids da lista para nao somar a tarefa paga
# pela chave ao uso da assinatura (estimativa, calibracao e relatorios do Claude). Tarefa interrompida tambem fica
# na lista, porque a anotacao vem antes.
$sessao = [guid]::NewGuid().ToString()
Add-Content -Path (Join-Path $pasta 'sessoes.txt') -Value $sessao -Encoding ASCII
([ordered]@{ pid = $PID; modelo = $Modelo; inicio = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'); sessao = $sessao } | ConvertTo-Json) | Set-Content $arquivoRodando -Encoding UTF8
try {
  foreach ($v in $variaveis) { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
  $env:ANTHROPIC_API_KEY = $chave
  $argumentos = @('-p', $Pedido, '--model', $Modelo, '--output-format', 'json', '--strict-mcp-config', '--session-id', $sessao)
  if ($Esforco) { $argumentos += @('--effort', $Esforco) }
  if ($Teto -gt 0) { $argumentos += @('--max-budget-usd', $Teto.ToString($invariante)) }
  if ($PodeEditar) { $argumentos += @('--permission-mode', 'acceptEdits', '--disallowedTools', 'Bash,PowerShell') }
  else { $argumentos += @('--disallowedTools', 'Edit,Write,NotebookEdit,Bash,PowerShell') }
  if ($Web) { $argumentos += @('--allowedTools', 'WebSearch,WebFetch') }
  if ($entrada.Count) { $saida = ($entrada -join "`n") | & $claude @argumentos }
  else { $saida = & $claude @argumentos }
}
finally {
  foreach ($v in $variaveis) {
    if ($null -eq $antes[$v]) { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
    else { Set-Item "Env:$v" $antes[$v] }
  }
  $chave = $null
  Remove-Item $arquivoRodando -ErrorAction SilentlyContinue
}

$texto = ($saida | Out-String).Trim()
try { $r = $texto | ConvertFrom-Json } catch { Write-Host $texto; throw 'O claude nao devolveu JSON (veja a mensagem acima).' }

if ($r.is_error -or ($r.subtype -and $r.subtype -ne 'success')) {
  Write-Host ('Parou: {0}' -f $r.subtype) -ForegroundColor Red
  if ($r.result) { Write-Host $r.result -ForegroundColor Red }
}
else { Write-Host $r.result }

$entradaTokens = 0; $saidaTokens = 0
if ($r.usage) {
  $entradaTokens = [int]$r.usage.input_tokens + [int]$r.usage.cache_creation_input_tokens + [int]$r.usage.cache_read_input_tokens
  $saidaTokens = [int]$r.usage.output_tokens
}
$gasto = [double]$r.total_cost_usd

New-Item -ItemType Directory -Force $pasta | Out-Null
# Registro antigo, sem a coluna do esforco: ganha a coluna, com os usos de antes vazios nela.
if ((Test-Path $registro) -and -not ((Get-Content $registro -TotalCount 1) -match 'esforco')) {
  $antigos = @(Import-Csv $registro)
  $antigos | Select-Object quando, modelo, @{n = 'esforco'; e = { '' } }, custo_usd, tokens_ida, tokens_volta, erro |
    Export-Csv $registro -NoTypeInformation -Encoding UTF8
}
[pscustomobject]@{
  quando       = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
  modelo       = $Modelo
  esforco      = $Esforco
  custo_usd    = $gasto.ToString($invariante)
  tokens_ida   = $entradaTokens
  tokens_volta = $saidaTokens
  erro         = [bool]$r.is_error
} | Export-Csv $registro -Append -NoTypeInformation -Encoding UTF8

if ($Custo) {
  Write-Host ''
  Write-Host ('Custo: US$ {0:N4} | tokens: {1} de entrada, {2} de saida | modelo: {3} | esforco: {4} | teto: US$ {5}' -f $gasto, $entradaTokens, $saidaTokens, $Modelo, $(if ($Esforco) { $Esforco } else { 'o do modelo' }), $Teto) -ForegroundColor DarkYellow
}
