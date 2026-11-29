using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace StoveGames;

/// <summary>Un jeu présent sur le compte STOVE.</summary>
public sealed class OwnedGame
{
    public string Nom { get; set; } = "";
    public string Genre { get; set; } = "";
    public string TempsDeJeu { get; set; } = "";
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>Levée quand le compte STOVE n'a pas pu être déterminé (pas connecté, page de profil non ouverte…).</summary>
public sealed class AccountNotFoundException : Exception
{
    public AccountNotFoundException()
        : base("Compte STOVE non détecté : connecte-toi à STOVE puis ouvre ta page de profil (MY Home), ou fournis le numéro de profil.")
    {
    }
}
