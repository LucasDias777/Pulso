using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace Pulso
{
    // Abrir e fechar suaves de uma janela (pedido do dono, 10/12/2026: primeiro na janela da chave da API, que abria com
    // os campos surgindo aos pedaços, em blocos pretos, e fechava num corte seco; depois nas Configurações).
    // A janela nasce transparente, é pintada inteira ainda invisível e aparece num esmaecer de 150 ms. Ao fechar (✕,
    // Cancelar, Salvar, Esc, Alt+F4) ela esmaece em 120 ms e só então fecha, com o DialogResult que foi pedido: cancelar o
    // fechamento zera o resultado de uma janela modal, por isso ele é guardado e devolvido no fim. Fechamento do sistema
    // (Windows desligando, Pulso encerrando ou se atualizando) não espera.
    // A janela termina com 254/255 de opacidade, e não 255: em 255 o WinForms tira o estilo de camadas, o Windows descarta
    // a imagem pronta e a janela precisa ser pintada de novo (nas Configurações, até ~280 ms na aba Relatórios)
    sealed class Esmaecer
    {
        const double MsAbrir = 150, MsFechar = 120, Cheia = 254 / 255.0;
        readonly Form janela;
        readonly Func<bool> ligado;
        readonly Stopwatch relogio = new Stopwatch();
        readonly Timer passo = new Timer { Interval = 10 };
        bool desligado, fechando, podeFechar;
        double doComeco;   // fechar no meio da abertura esmaece de onde a janela está, sem saltar
        DialogResult resultado;

        // Verdadeiro enquanto a janela esmaece para fechar: um segundo clique em Salvar não deve rodar de novo
        public bool Fechando { get { return fechando; } }

        // ligado: decide no Load se esta janela anima (as fotos de diagnóstico, fora da tela, não animam)
        public Esmaecer(Form janela, Func<bool> ligado = null)
        {
            this.janela = janela;
            this.ligado = ligado;
            passo.Tick += delegate { Passo(); };
            janela.Load += delegate
            {
                desligado = this.ligado != null && !this.ligado();
                if (!desligado) janela.Opacity = 0;
            };
            janela.Shown += delegate
            {
                if (desligado) return;
                janela.Refresh();   // a janela inteira pintada agora, ainda invisível
                Comecar(false);
            };
            janela.FormClosing += AoFechar;
            janela.Disposed += delegate { passo.Dispose(); };
        }

        void AoFechar(object quem, FormClosingEventArgs e)
        {
            if (desligado || e.Cancel || podeFechar || !janela.Visible) return;
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing || e.CloseReason == CloseReason.ApplicationExitCall) return;
            e.Cancel = true;
            if (fechando) return;
            resultado = janela.DialogResult;
            Comecar(true);
        }

        void Comecar(bool fechar)
        {
            fechando = fechar;
            doComeco = janela.Opacity;
            relogio.Restart();
            passo.Start();
        }

        void Passo()
        {
            if (janela.IsDisposed) { passo.Stop(); return; }
            double p = Math.Min(1, relogio.Elapsed.TotalMilliseconds / (fechando ? MsFechar : MsAbrir));
            double suave = 1 - (1 - p) * (1 - p) * (1 - p);   // rápido no começo, assenta no fim
            janela.Opacity = fechando ? doComeco * (1 - suave) : Cheia * suave;
            if (p < 1) return;
            passo.Stop();
            if (!fechando) return;
            podeFechar = true;
            if (janela.Modal) janela.DialogResult = resultado == DialogResult.None ? DialogResult.Cancel : resultado;
            else janela.Close();
        }
    }
}
