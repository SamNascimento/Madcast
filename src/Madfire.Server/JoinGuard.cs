using System.Net;
using Madfire.Core.Rooms;

namespace Madfire.Server;

/// <summary>
/// Cuida de quem ainda não entrou na mesa: limita conexões à espera e tentativas de senha.
/// O limite é por endereço, e não por conexão, porque abrir mil conexões é fácil.
/// </summary>
public sealed class JoinGuard(TimeProvider clock)
{
    public const int FreeAttempts = 5;
    public const int MaxWaitingPerAddress = 20;
    private static readonly TimeSpan MaxBlock = TimeSpan.FromMinutes(5);

    private sealed class AddressState
    {
        public int Waiting;
        public int Failures;
        public DateTimeOffset BlockedUntil;
        public DateTimeOffset LastFailure;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<IPAddress, AddressState> _addresses = [];

    /// <summary>Reserva lugar para uma conexão que ainda não entrou. Falso se o endereço já tem demais.</summary>
    public bool TryWait(IPAddress address)
    {
        lock (_gate)
        {
            var state = StateOf(address);
            if (state.Waiting >= MaxWaitingPerAddress)
                return false;
            state.Waiting++;
            return true;
        }
    }

    public void StopWaiting(IPAddress address)
    {
        lock (_gate)
        {
            StateOf(address).Waiting--;
            ForgetIfIdle(address);
        }
    }

    /// <summary>
    /// Confere a senha e conta o erro em um passo só. Separados, tentativas simultâneas passariam
    /// todas antes de a primeira ser contada, ou jogadores com a senha certa se bloqueariam.
    /// </summary>
    public void CheckPassword(IPAddress address, Func<bool> isCorrect)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            var state = StateOf(address);
            if (now < state.BlockedUntil)
            {
                var seconds = Math.Ceiling((state.BlockedUntil - now).TotalSeconds);
                throw new RoomException(ErrorCodes.TooManyAttempts, $"Muitas tentativas de senha. Espere {seconds} s e tente de novo.");
            }

            if (isCorrect())
            {
                state.Failures = 0;
                ForgetIfIdle(address);
                return;
            }

            // Erros antigos não contam para sempre contra quem só se confundiu.
            if (now - state.LastFailure > MaxBlock)
                state.Failures = 0;
            state.Failures++;
            state.LastFailure = now;
            if (state.Failures >= FreeAttempts)
            {
                var wait = TimeSpan.FromSeconds(Math.Pow(2, Math.Min(state.Failures - FreeAttempts + 1, 10)));
                state.BlockedUntil = now + (wait < MaxBlock ? wait : MaxBlock);
            }
            throw new RoomException(ErrorCodes.WrongPassword, "Senha da mesa incorreta.");
        }
    }

    private AddressState StateOf(IPAddress address)
    {
        if (!_addresses.TryGetValue(address, out var state))
            _addresses[address] = state = new AddressState();
        return state;
    }

    private void ForgetIfIdle(IPAddress address)
    {
        if (_addresses[address] is { Waiting: <= 0, Failures: 0 })
            _addresses.Remove(address);
    }
}
