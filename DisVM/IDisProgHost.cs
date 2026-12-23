namespace DisVM;

/// <summary>
/// A Prog's host object that is told of each Prog spawned by its holder and of its holder's end, as
/// Inferno's Osenv groups count their references and progexit tells the waiting Prog
/// (docs/HOSTING.md H11.3).
/// </summary>
public interface IDisProgHost
{
    /// <summary>
    /// Gives the object the Prog with this id, spawned by a holder, starts with: this one, or
    /// another, with one more reference counted.
    /// </summary>
    object Share(int id);

    /// <summary>
    /// Tells the object the Prog holding it has ended, with the running module's name and why it
    /// ended, as progexit's wait message gives them: "" for a return or exit, the uncaught
    /// exception's text, or "killed".
    /// </summary>
    void Ended(string module, string status);
}
