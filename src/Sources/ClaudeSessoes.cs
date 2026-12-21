using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Pulso
{
    // Lê os registros de sessão do Claude Code (~/.claude/projects/**/*.jsonl, subagentes inclusive).
    // Cada resposta do modelo é gravada na hora com o uso de tokens; daqui sai um índice de custo por minuto
    // (dólares de API equivalentes, pelo preço de cada modelo, com o peso que o limite da assinatura dá a cada parte:
    // ver Custo), dos últimos 8 dias. Com ele:
    //  - a calibração sai de duas leituras exatas: pontos que a janela subiu ÷ custo gasto aqui entre elas;
    //  - o medidor anda a cada resposta entre leituras exatas.
    // O índice e a posição lida de cada arquivo ficam em %APPDATA%\Pulso\custos.json: o atrasado
    // (que pode passar de 1 GB) é lido uma vez só; nas próximas aberturas, só o que foi acrescentado.
    // Cada resposta também entra no livro de consumo (Consumo.Claude), que guarda os tokens por dia, modelo e projeto.
    class ClaudeSessoes : IDisposable
    {
        static readonly TimeSpan Guardar = TimeSpan.FromDays(8);
        const int Versao = 3;                   // 2: com o custo por projeto; 3: com o livro de consumo
        Seguidor seguidor;
        Timer salvar;
        readonly object trava = new object();
        readonly Dictionary<long, double> porMinuto = new Dictionary<long, double>();   // minuto Unix → custo
        // Cada bloco da mesma resposta repete o "usage"; conta uma vez, pelo maior valor visto
        class Vista { public double Custo, Peso; public long[] Tokens; }
        readonly Dictionary<string, Vista> mensagens = new Dictionary<string, Vista>();
        readonly Queue<string> ordemMensagens = new Queue<string>();
        Dictionary<string, long> posicoesSalvas = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        bool mudouDesdeSalvar;
        double custoAoVivo;                      // soma do custo (com o peso no limite) das respostas recentes desde que o Pulso abriu
        // O mesmo, por modelo (id do transcrito em minúsculas): a janela semanal de um modelo só anda com o custo dele
        readonly Dictionary<string, double> aoVivoPorModelo = new Dictionary<string, double>();

        public event Action NovoCusto;           // uma resposta recente entrou no índice
        public event Action FimDeTurno;          // uma sessão principal terminou de responder (agora)
        public event Action EmDia;               // índice completo (atrasado lido)
        public event Action Recuperou;           // leu depois o atrasado do WSL, que ligou com o Pulso aberto
        public bool AtividadePeloArquivo;        // só quando não há o registro ~/.claude/sessions
        public bool Pronto { get { return pronto; } }
        volatile bool pronto;

        // Transcritos do Claude Code do WSL (ver ClaudeLocal), lidos junto com os do Windows: quem usa os dois soma os dois
        Seguidor wsl;

        static string Arquivo { get { return Path.Combine(Caminhos.Dados, "custos.json"); } }

        public void Iniciar()
        {
            Consumo.Claude.Carregar();
            Carregar();
            seguidor = new Seguidor(Path.Combine(ClaudeLocal.DirWindows, "projects"), AoLinha, TimeSpan.FromMinutes(20), PosicaoInicial);
            seguidor.EmDia += EmDiaUm;
            if (ClaudeLocal.TemWsl) SeguirWsl(false);
            seguidor.Iniciar();
            if (wsl != null) wsl.Iniciar();
            salvar = new Timer(delegate { if (mudouDesdeSalvar) Salvar(); }, null, 30000, 30000);
        }

        // Claude Code do WSL achado com o Pulso aberto (ver ClaudeLocal.Achou)
        public void AdicionarWsl()
        {
            if (wsl != null || !ClaudeLocal.TemWsl) return;
            SeguirWsl(true);
            wsl.Iniciar();
        }

        void SeguirWsl(bool depois)
        {
            wsl = new Seguidor(Path.Combine(ClaudeLocal.DirWsl, "projects"), AoLinha, TimeSpan.FromMinutes(20), PosicaoInicial);
            wsl.SemVigia = true;
            wsl.Acessivel = () => ClaudeLocal.WslLigado;
            // Achado depois: o primeiro "em dia" dele já é atrasado lido com o índice pronto
            if (depois) wsl.EmDia += AtrasadoDoWsl;
            else wsl.EmDia += EmDiaUm;
            wsl.Recuperou += AtrasadoDoWsl;
        }

        int emDia;

        // O índice fica em dia quando as duas pastas (ou só a do Windows) leram o atrasado da partida. Com a distro
        // desligada, a do WSL fica em dia sem ler nada, e o atrasado dela chega depois por Recuperou
        void EmDiaUm()
        {
            if (Interlocked.Increment(ref emDia) < (wsl == null ? 1 : 2)) return;
            pronto = true;
            int relidos = Consumo.Claude.ConcluirReconstrucao();
            Log.Info("claude: índice de custo em dia (" + porMinuto.Count + " minutos com uso" + (relidos > 0 ? ", " + relidos + " dias relidos no livro de consumo" : "") + ")");
            Salvar();
            var h = EmDia;
            if (h != null) h();
        }

        void AtrasadoDoWsl()
        {
            Log.Info("claude: atrasado do Claude Code do WSL lido (" + porMinuto.Count + " minutos com uso)");
            Salvar();
            var h = Recuperou;
            if (h != null) h();
        }

        // Arquivo já indexado: continua de onde parou. Novo e dos meses que o livro guarda: do começo. Antigo: do fim.
        long? PosicaoInicial(string arq, DateTime modificado, long tamanho)
        {
            long p;
            if (posicoesSalvas.TryGetValue(arq, out p) && p <= tamanho) return p;
            return modificado > Consumo.InicioUtc ? 0 : (long?)null;
        }

        void AoLinha(string arq, string linha)
        {
            // Filtro barato antes de interpretar: linhas de anexo/ferramenta podem ter centenas de KB
            bool assistente = linha.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) >= 0;
            bool usuario = !assistente && AtividadePeloArquivo && linha.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) >= 0;
            if (!assistente && !usuario) return;

            var o = Json.Parse(linha);
            if (o == null) return;
            DateTime quando = Json.Data(o, "timestamp") ?? DateTime.UtcNow;
            bool recente = (DateTime.UtcNow - quando).TotalMinutes < 2;
            string sessao = Json.Str(o, "sessionId") ?? Path.GetFileNameWithoutExtension(arq);
            // Tarefa do claude-credito, paga pela chave da API: não é uso da assinatura (ver SessoesDaApi)
            if (SessoesDaApi.Contem(sessao, recente)) return;
            string cwd = Json.Str(o, "cwd");
            bool lateral = Json.Bool(o, "isSidechain") == true || arq.IndexOf("subagents", StringComparison.OrdinalIgnoreCase) >= 0;

            if (assistente)
            {
                var msg = Json.Obj(o, "message");
                var uso = Json.Obj(msg, "usage");
                if (uso != null) Somar(Json.Str(msg, "id") + "|" + Json.Str(o, "requestId"), Json.Str(msg, "model"), uso, quando, recente, cwd);
                string parada = Json.Str(msg, "stop_reason");
                if (!recente || lateral) return;
                if (AtividadePeloArquivo) Marcar(sessao, cwd, parada == "end_turn" ? Atividade.Concluida : Atividade.Trabalhando);
                if (parada == "end_turn")
                {
                    var h = FimDeTurno;
                    if (h != null) h();
                }
            }
            else if (recente && !lateral) Marcar(sessao, cwd, Atividade.Trabalhando);
        }

        void Somar(string chave, string modelo, IDictionary<string, object> uso, DateTime quando, bool recente, string pasta)
        {
            double peso;
            double custo = Custo(modelo, uso, out peso);
            if (custo <= 0 || quando < Consumo.InicioUtc) return;
            var tokens = Tokens(uso);
            lock (trava)
            {
                Vista antes;
                double delta, deltaPeso;
                var acrescimo = new long[Consumo.Campos];
                bool nova = !mensagens.TryGetValue(chave, out antes);
                if (!nova)
                {
                    if (custo <= antes.Custo) return;
                    delta = custo - antes.Custo;
                    deltaPeso = Math.Max(0, peso - antes.Peso);
                    for (int i = 0; i < Consumo.Campos; i++) { acrescimo[i] = Math.Max(0, tokens[i] - antes.Tokens[i]); tokens[i] = Math.Max(tokens[i], antes.Tokens[i]); }
                }
                else
                {
                    delta = custo;
                    deltaPeso = peso;
                    Array.Copy(tokens, acrescimo, Consumo.Campos);
                    ordemMensagens.Enqueue(chave);
                    if (ordemMensagens.Count > 4000) mensagens.Remove(ordemMensagens.Dequeue());
                }
                mensagens[chave] = new Vista { Custo = custo, Peso = peso, Tokens = tokens };
                Consumo.Claude.Registrar(quando, modelo, pasta, acrescimo, delta, delta, nova);
                mudouDesdeSalvar = true;
                if (quando < DateTime.UtcNow - Guardar) return;
                long min = Tempo.UnixMs(quando) / 60000;
                double v;
                porMinuto.TryGetValue(min, out v);
                // O índice que move a estimativa leva o peso no limite; o livro e a fatia por projeto ficam em dólar puro
                porMinuto[min] = v + deltaPeso;
                if (recente)
                {
                    custoAoVivo += deltaPeso;
                    string id = (modelo ?? "").ToLowerInvariant();
                    double c;
                    aoVivoPorModelo.TryGetValue(id, out c);
                    aoVivoPorModelo[id] = c + deltaPeso;
                }
                Projetos.Claude.Somar(quando, pasta, delta);
            }
            if (recente)
            {
                var h = NovoCusto;
                if (h != null) h();
            }
        }

        // Custo (com o peso no limite) das respostas gravadas neste computador desde que o Pulso abriu (só cresce): a diferença entre
        // duas leituras exatas é o que foi gasto aqui entre elas, sem o atrasado e sem contar um minuto duas vezes
        public double CustoAoVivo { get { lock (trava) return custoAoVivo; } }

        // O mesmo, só dos modelos da família ("fable" soma claude-fable-5-1 e qualquer outra versão dele)
        public double CustoAoVivoDe(string familia)
        {
            double soma = 0;
            lock (trava) foreach (var kv in aoVivoPorModelo) if (kv.Key.Contains(familia)) soma += kv.Value;
            return soma;
        }

        // Família do modelo pelo nome que o servidor dá à janela semanal dele ("Fable", "Opus 5.5"): a primeira palavra que
        // não seja "Claude", em minúsculas. Nula se não houver nome
        public static string Familia(string nome)
        {
            if (string.IsNullOrEmpty(nome)) return null;
            foreach (var p in nome.ToLowerInvariant().Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries))
                if (p != "claude" && p.Length >= 3 && p.All(char.IsLetter)) return p;
            return null;
        }

        // Custo (com o peso no limite) gasto a partir de um instante (resolução de 1 minuto)
        public double CustoDesde(DateTime inicioUtc)
        {
            long ini = Tempo.UnixMs(inicioUtc) / 60000;
            double soma = 0;
            lock (trava) foreach (var kv in porMinuto) if (kv.Key >= ini) soma += kv.Value;
            return soma;
        }

        public double CustoEntre(DateTime inicioUtc, DateTime fimUtc)
        {
            long ini = Tempo.UnixMs(inicioUtc) / 60000, fim = Tempo.UnixMs(fimUtc) / 60000;
            double soma = 0;
            lock (trava) foreach (var kv in porMinuto) if (kv.Key >= ini && kv.Key <= fim) soma += kv.Value;
            return soma;
        }

        void Carregar()
        {
            try
            {
                var o = File.Exists(Arquivo) ? Json.Parse(File.ReadAllText(Arquivo)) : null;
                // Sem índice ou de versão anterior: refaz do zero, uma vez (relê os transcritos que existirem dos meses guardados)
                if ((Json.Num(o, "versao") ?? 1) < Versao) { Log.Info("claude: refazendo o índice de custo e o livro de consumo"); Consumo.Claude.IniciarReconstrucao(); return; }
                Projetos.Claude.DeJson(Json.Obj(o, "porProjeto"), DateTime.UtcNow - Guardar);
                long corte = Tempo.UnixMs(DateTime.UtcNow - Guardar) / 60000;
                var m = Json.Obj(o, "porMinuto");
                if (m != null)
                    foreach (var kv in m)
                    {
                        long min; double? v = Json.Num(m, kv.Key);
                        if (long.TryParse(kv.Key, out min) && min >= corte && v.HasValue) porMinuto[min] = v.Value;
                    }
                var p = Json.Obj(o, "posicoes");
                if (p != null)
                    foreach (var kv in p)
                    {
                        double? v = Json.Num(p, kv.Key);
                        if (v.HasValue) posicoesSalvas[kv.Key] = (long)v.Value;
                    }
            }
            catch (Exception e) { Log.Erro("ler índice de custo", e); }
        }

        void Salvar()
        {
            if (!Pronto) return; // índice pela metade não vale salvar como se estivesse completo
            var livro = Consumo.Claude.Preparar();               // antes das posições (ver Consumo.Preparar)
            try
            {
                var m = new Dictionary<string, object>();
                long corte = Tempo.UnixMs(DateTime.UtcNow - Guardar) / 60000;
                lock (trava)
                {
                    foreach (var k in porMinuto.Keys.Where(k => k < corte).ToList()) porMinuto.Remove(k);
                    foreach (var kv in porMinuto) m[kv.Key.ToString()] = Math.Round(kv.Value, 6);
                    mudouDesdeSalvar = false;
                }
                var p = new Dictionary<string, object>();
                foreach (var kv in seguidor.Posicoes()) if (File.Exists(kv.Key)) p[kv.Key] = kv.Value;
                PosicoesDoWsl(p);
                Caminhos.GravarAtomico(Arquivo, Json.Write(new Dictionary<string, object>
                {
                    { "versao", Versao }, { "porMinuto", m }, { "porProjeto", Projetos.Claude.ParaJson(DateTime.UtcNow - Guardar) }, { "posicoes", p },
                }));
                livro.Gravar();
            }
            catch (Exception e) { livro.Desistir(); Log.Erro("salvar índice de custo", e); }
        }

        // Do WSL: as posições da varredura, que já tira as de arquivo apagado (File.Exists iria à distro a cada arquivo).
        // Antes da primeira varredura (distro desligada desde a abertura), ficam as salvas, senão o atrasado seria relido
        void PosicoesDoWsl(Dictionary<string, object> p)
        {
            string dir = ClaudeLocal.DirWsl;
            if (dir == null) return;
            if (wsl == null || !wsl.Varreu)
            {
                foreach (var kv in posicoesSalvas) if (kv.Key.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) p[kv.Key] = kv.Value;
                return;
            }
            foreach (var kv in wsl.Posicoes()) p[kv.Key] = kv.Value;
        }

        void Marcar(string sessao, string cwd, Atividade a)
        {
            bool mudou;
            lock (Estado.Trava)
            {
                Sessao s;
                if (!Estado.Claude.Sessoes.TryGetValue(sessao, out s))
                {
                    s = new Sessao { Id = sessao };
                    Estado.Claude.Sessoes[sessao] = s;
                }
                if (cwd != null) s.Pasta = cwd;
                mudou = s.Estado != a;
                s.Estado = a;
                s.Ultima = DateTime.UtcNow;
            }
            if (mudou) Estado.Avisar();
        }

        // O limite da assinatura não anda na proporção do preço de API. Medido no Max 5x deste PC em 01–08/12/2026 (140
        // calibrações da sessão, 530 pontos, US$694, Opus 5.5 e Fable 5.2 em dias só de um, só do outro e misturados): por
        // dólar, a gravação de cache gasta 1,9x o que gastam a entrada, a saída e a leitura de cache do Opus (em 10/2026
        // já tinha dado ~2,4x), e essas três no Fable gastam 3,1x; a gravação do Fable gasta o mesmo 1,9x. Com o dólar
        // puro o k do dia ia de 0,0053 (só Opus) a 0,0122 (só Fable) e a previsão de um dia pelos outros errava 21%; com
        // os dois pesos erra 3% na sessão e 4% na semana, e a semana do Fable sai 2,05x a geral (a regra oficial: metade
        // da semana). Separar os seis pesos (modelo x entrada/saída, leitura, gravação) não melhorou. Sonnet e Haiku não
        // têm medida: ficam como o Opus. No Max a sessão recalibrava a cada ~20 min e escondia a diferença; no Ultra, só
        // com as semanas, trocar de modelo deixava a estimativa até 2,2x errada por horas
        const double PesoGravacao = 1.9, PesoFable = 3.1;

        // Custo em dólares de API equivalentes (relatórios) e, em 'peso', o mesmo custo com o peso de cada parte no
        // limite da assinatura (estimativa): a escala é calibrada contra as leituras exatas.
        static double Custo(string modelo, IDictionary<string, object> uso, out double peso)
        {
            double inp = Json.Num(uso, "input_tokens") ?? 0;
            double outp = Json.Num(uso, "output_tokens") ?? 0;
            double lido = Json.Num(uso, "cache_read_input_tokens") ?? 0;
            double criado5 = Json.Num(uso, "cache_creation", "ephemeral_5m_input_tokens") ?? -1;
            double criado1h = Json.Num(uso, "cache_creation", "ephemeral_1h_input_tokens") ?? 0;
            if (criado5 < 0) criado5 = Json.Num(uso, "cache_creation_input_tokens") ?? 0;
            double entrada, saida, leitura;
            // O tamanho do prompt conta toda a entrada do pedido, cache lido e gravado inclusive (faixa do Haiku 5.5)
            Precos(modelo ?? "", inp + lido + criado5 + criado1h, out entrada, out saida, out leitura);
            double semGravar = (inp * entrada + outp * saida + lido * leitura) / 1e6, gravar = (criado5 * entrada * 1.25 + criado1h * entrada * 2) / 1e6;
            string m = (modelo ?? "").ToLowerInvariant();
            peso = semGravar * (m.Contains("fable") || m.Contains("mythos") ? PesoFable : 1) + gravar * PesoGravacao;
            return semGravar + gravar;
        }

        // Na ordem de Consumo.NomesCampos; o raciocínio (thinking) já vem somado na saída
        static long[] Tokens(IDictionary<string, object> uso)
        {
            double criado5 = Json.Num(uso, "cache_creation", "ephemeral_5m_input_tokens") ?? -1;
            double criado = criado5 < 0 ? Json.Num(uso, "cache_creation_input_tokens") ?? 0 : criado5 + (Json.Num(uso, "cache_creation", "ephemeral_1h_input_tokens") ?? 0);
            return new[]
            {
                (long)(Json.Num(uso, "input_tokens") ?? 0), (long)(Json.Num(uso, "cache_read_input_tokens") ?? 0), (long)criado,
                (long)(Json.Num(uso, "output_tokens") ?? 0), (long)(Json.Num(uso, "output_tokens_details", "thinking_tokens") ?? 0),
            };
        }

        // US$ por milhão de tokens: entrada, saída, leitura de cache (página de preços da Anthropic, 21/12/2026: os 5.6
        // custam o mesmo que os 5.5). A gravação de cache sai da entrada (1,25x em 5 min, 2x em 1 h). prompt: tokens de
        // entrada do pedido, para a faixa do Haiku 5.5
        static void Precos(string m, double prompt, out double entrada, out double saida, out double leitura)
        {
            m = m.ToLowerInvariant();
            if (m.Contains("fable-5-1") || m.Contains("mythos-5-1")) { entrada = 10; saida = 50; leitura = 0.25; }
            else if (m.EndsWith("fable-5") || m.EndsWith("mythos-5")) { entrada = 10; saida = 50; leitura = 1; }
            else if (m.Contains("fable") || m.Contains("mythos")) { entrada = 8; saida = 40; leitura = 0.20; }   // 5.2 e as seguintes
            else if (m.Contains("opus-5-5") || m.Contains("opus-5-6")) { entrada = 4; saida = 20; leitura = 0.20; }
            else if (m.Contains("opus-4-1") || m.Contains("opus-4-2025") || m.Contains("opus-4-0") || m == "claude-opus-4") { entrada = 15; saida = 75; leitura = 1.5; }
            else if (m.Contains("opus")) { entrada = 5; saida = 25; leitura = 0.5; }
            else if (m.Contains("sonnet-5-5") || m.Contains("sonnet-5-6")) { entrada = 2; saida = 10; leitura = 0.10; }
            else if (m.Contains("sonnet-5")) { entrada = 2; saida = 10; leitura = 0.20; }
            else if (m.Contains("sonnet")) { entrada = 3; saida = 15; leitura = 0.30; }
            // Haiku 5.5: o pedido com mais de 100 mil tokens de prompt paga o preço maior por inteiro
            else if (m.Contains("haiku-5")) { if (prompt > 100000) { entrada = 0.50; saida = 2.50; leitura = 0.05; } else { entrada = 0.10; saida = 0.50; leitura = 0.01; } }
            else if (m.Contains("haiku")) { entrada = 1; saida = 5; leitura = 0.10; }
            else if (m.Contains("synthetic") || m.Length == 0) { entrada = 0; saida = 0; leitura = 0; }
            else { entrada = 4; saida = 20; leitura = 0.20; }
        }

        public void Dispose()
        {
            if (salvar != null) salvar.Dispose();
            Salvar();
            if (seguidor != null) seguidor.Dispose();
            if (wsl != null) wsl.Dispose();
        }
    }
}
