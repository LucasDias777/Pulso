using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Pulso
{
    // ---------------- Sessões do Claude Code pagas pela chave da API ----------------
    // As tarefas do claude-credito rodam o Claude Code com a chave, e o transcrito delas cai em ~/.claude/projects junto
    // com os da assinatura, sem nada que diga como foram pagas. O atalho escolhe o id da sessão (--session-id) e o anota em
    // ~/.claude-credito/sessoes.txt antes de abrir o Claude; o Pulso pula esses ids na estimativa, na calibração, nos
    // projetos, nos relatórios e na atividade do Claude. Os subagentes gravam o id da sessão principal. (22/11/2026)
    static class SessoesDaApi
    {
        static readonly object trava = new object();
        static HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static DateTime versao = DateTime.MinValue, conferido = DateTime.MinValue;

        static string Arquivo { get { return Path.Combine(Caminhos.Home, ".claude-credito", "sessoes.txt"); } }

        // agora: linha de agora, de uma tarefa que pode ter acabado de começar; confere o arquivo na hora, e não a cada 5 s
        public static bool Contem(string sessao, bool agora)
        {
            if (string.IsNullOrEmpty(sessao)) return false;
            lock (trava)
            {
                if (!ids.Contains(sessao) && (agora || DateTime.UtcNow - conferido > TimeSpan.FromSeconds(5))) Recarregar();
                return ids.Contains(sessao);
            }
        }

        static void Recarregar()
        {
            conferido = DateTime.UtcNow;
            try
            {
                var f = new FileInfo(Arquivo);
                if (!f.Exists || f.LastWriteTimeUtc == versao) return;
                var novos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in Caminhos.LerCompartilhado(Arquivo).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string s = l.Trim().TrimStart('﻿');
                    if (s.Length > 0) novos.Add(s);
                }
                ids = novos;
                versao = f.LastWriteTimeUtc;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // ---------------- API Anthropic (créditos do plano) ----------------
    // O Max dá crédito mensal de API numa organização do Console, mas conta individual não tem consulta de
    // saldo nem a API de custo (só organização, com chave de admin). O gasto vem do registro do atalho
    // claude-credito (~/.claude-credito/uso.csv), que anota o custo de cada tarefa feita com a chave; o
    // dia em que o crédito renova (e, se quiser, o valor) ficam em ~/.claude-credito/config.json. Sem
    // valor no arquivo, o crédito sai do plano do Claude (Max US$ 100, Ultra US$ 200). Enquanto o atalho
    // roda, ele deixa ~/.claude-credito/rodando.json e o anel anima como uma sessão trabalhando.
    // A chave, o ciclo e a instalação do atalho ficam em ApiCredito.cs; quem os põe é a janela da chave
    // (Configurações › Contas › API Anthropic). (21/11/2026, pedido do dono; chave pelo Pulso em 09/12/2026)
    // Uma tarefa do atalho claude-credito, como ficou no uso.csv (hora local, custo em dólar cobrado dos créditos)
    class TarefaDaApi
    {
        public DateTime Quando;
        public string Modelo, Esforco;
        public double Custo;
        public long Entrada, Saida;
        public bool Erro;
    }

    class ApiAnthropic : FonteExtra
    {
        public ApiAnthropic() : base("anthropic-api") { }

        static string Pasta { get { return CofreDaApi.Pasta; } }
        static string Registro { get { return Path.Combine(Pasta, "uso.csv"); } }
        static string Configuracao { get { return Path.Combine(Pasta, "config.json"); } }
        static string Rodando { get { return Path.Combine(Pasta, "rodando.json"); } }
        const string Tarefa = "tarefa";
        bool atalhoConferido;

        // Arquivo local: ler a cada minuto não custa nada.
        protected override TimeSpan Intervalo { get { return TimeSpan.FromMinutes(1); } }

        // O custo entra todo de uma vez quando a tarefa termina: o ritmo projetaria um "esgota" que não existe.
        protected override bool ComRitmo { get { return false; } }

        // Roda a cada 15 s: além de ver se o atalho existe, acende ou apaga a "sessão" da tarefa em curso.
        protected override string Detectar()
        {
            // Uma vez por abertura do Pulso: com chave guardada, o atalho tem de existir e estar na versão deste exe
            if (!atalhoConferido) { atalhoConferido = true; AtalhoDaApi.AtualizarSePreciso(); }
            // Conectado = há chave (no cofre ou no arquivo antigo) ou já houve uso registrado
            if (!CofreDaApi.Tem && !CofreDaApi.TemAntiga && !File.Exists(Registro) && !File.Exists(Configuracao)) return "sem chave configurada";
            AtualizarAtividade();
            return null;
        }

        void AtualizarAtividade()
        {
            bool rodando = TarefaEmCurso();
            bool mudou;
            lock (Estado.Trava)
            {
                var p = Estado.Pegar(Id);
                Sessao s;
                bool tinha = p.Sessoes.TryGetValue(Tarefa, out s);
                if (rodando)
                {
                    if (!tinha) p.Sessoes[Tarefa] = new Sessao { Id = Tarefa, Nome = "tarefa pela API".T(), Origem = "claude-credito", Estado = Atividade.Trabalhando };
                    p.Sessoes[Tarefa].Ultima = DateTime.UtcNow;
                }
                else if (tinha) p.Sessoes.Remove(Tarefa);
                mudou = rodando != tinha;
            }
            if (!mudou) return;
            Estado.Avisar();
            // A tarefa começou ou acabou: o texto e o gasto mudam já, sem esperar o minuto.
            LerAgora();
        }

        // O atalho grava o próprio PID; arquivo de um processo que já morreu não conta.
        static bool TarefaEmCurso()
        {
            if (!File.Exists(Rodando)) return false;
            try
            {
                double? pid = Json.Num(Json.Parse(Caminhos.LerCompartilhado(Rodando)), "pid");
                if (!pid.HasValue) return false;
                using (var processo = Process.GetProcessById((int)pid.Value)) return !processo.HasExited;
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        // O crédito mensal de API que o plano dá (página "API credits for Max, Ultra, and Team plans", 11/2026): Ultra 200,
        // Max 100; o Team depende dos assentos e, sem valor no config.json, fica nos 100 do Max. Pro e Free não têm crédito
        // de API: nulo (pedido do dono, 10/12/2026; antes contavam 100). Plano ainda desconhecido (o Claude sem leitura): 100
        public static double? CreditoDoPlano(out string plano)
        {
            lock (Estado.Trava) plano = Estado.Pegar("claude").Plano;
            string p = (plano ?? "").ToLowerInvariant();
            if (p.Contains("ultra")) return 200;
            if (p == "pro" || p == "free") return null;
            return 100;
        }

        protected override Leitura Consultar()
        {
            // O plano para o atalho claude-credito, no arquivo do ciclo (CicloDaApi.PublicarPlano)
            try { CicloDaApi.PublicarPlano(); } catch (Exception e) { Log.Erro("publicar o plano para o atalho claude-credito", e); }
            string plano;
            double? doPlano = CreditoDoPlano(out plano);
            double? creditoInformado;
            int dia;
            CicloDaApi.Ler(out creditoInformado, out dia);
            // Sem crédito do plano e sem valor informado não há de quanto medir: o anel diz o que falta
            if (!creditoInformado.HasValue && !doPlano.HasValue)
                throw new SemLeitura("O plano {0} não tem crédito de API: informe o crédito na janela da chave".T(plano), TimeSpan.FromMinutes(1));
            double credito = creditoInformado.HasValue ? creditoInformado.Value : doPlano.Value;

            DateTime inicio, fim;
            CicloDaApi.Periodo(dia, DateTime.Now, out inicio, out fim);

            double gasto = 0;
            int tarefas = 0;
            foreach (var t in Tarefas())
            {
                if (t.Quando < inicio || t.Quando >= fim) continue;
                gasto += t.Custo;
                tarefas++;
            }

            var l = new Leitura();
            l.Janelas.Add(Util.J("credits", "Créditos de API".T(), gasto / credito, fim.ToUniversalTime(), (int)(fim - inicio).TotalMinutes));
            // Só o plano e o valor, para caber no topo do cartão ("Max · US$ 100").
            l.Plano = (plano != null ? plano + " · " : "") + "US$ " + credito.ToString("0", CultureInfo.InvariantCulture);
            l.Detalhe = (tarefas == 1 ? "US$ {0:N2} de US$ {1:N0} · 1 tarefa" : "US$ {0:N2} de US$ {1:N0} · {2} tarefas").T(gasto, credito, tarefas);
            // O custo da tarefa entra no registro só quando ela termina.
            if (TarefaEmCurso()) l.Detalhe += " · " + "tarefa em andamento".T();
            return l;
        }

        // Todas as tarefas do registro do atalho (~/.claude-credito/uso.csv), na ordem em que foram feitas; vazia sem o
        // arquivo. Usada pelo anel (o gasto do ciclo) e pela aba Relatórios › API
        public static List<TarefaDaApi> Tarefas()
        {
            var r = new List<TarefaDaApi>();
            if (!File.Exists(Registro)) return r;
            string[] linhas = Caminhos.LerCompartilhado(Registro).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (linhas.Length == 0) return r;
            string[] cab = Campos(linhas[0].TrimStart('﻿'));
            int iQuando = Array.IndexOf(cab, "quando"), iCusto = Array.IndexOf(cab, "custo_usd");
            if (iQuando < 0 || iCusto < 0) throw new SemLeitura("Registro do claude-credito sem as colunas esperadas");
            int iModelo = Array.IndexOf(cab, "modelo"), iEsforco = Array.IndexOf(cab, "esforco"), iIda = Array.IndexOf(cab, "tokens_ida"),
                iVolta = Array.IndexOf(cab, "tokens_volta"), iErro = Array.IndexOf(cab, "erro");
            Func<string[], int, string> campo = (f, i) => i >= 0 && i < f.Length ? f[i] : "";
            for (int i = 1; i < linhas.Length; i++)
            {
                string[] f = Campos(linhas[i]);
                if (f.Length <= Math.Max(iQuando, iCusto)) continue;
                DateTime quando;
                double custo;
                if (!DateTime.TryParseExact(f[iQuando], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out quando)) continue;
                if (!double.TryParse(f[iCusto], NumberStyles.Float, CultureInfo.InvariantCulture, out custo)) continue;
                long ida, volta;
                long.TryParse(campo(f, iIda), NumberStyles.Integer, CultureInfo.InvariantCulture, out ida);
                long.TryParse(campo(f, iVolta), NumberStyles.Integer, CultureInfo.InvariantCulture, out volta);
                r.Add(new TarefaDaApi
                {
                    Quando = quando, Custo = custo, Entrada = ida, Saida = volta,
                    Modelo = campo(f, iModelo), Esforco = campo(f, iEsforco),
                    Erro = string.Equals(campo(f, iErro), "True", StringComparison.OrdinalIgnoreCase),
                });
            }
            return r;
        }

        // CSV do Export-Csv do PowerShell: campos entre aspas, sem vírgula dentro de nenhum.
        static string[] Campos(string linha)
        {
            string[] f = linha.Split(',');
            for (int i = 0; i < f.Length; i++) f[i] = f[i].Trim().Trim('"');
            return f;
        }
    }
}
