using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Models;
/// <summary>
/// Stanje narudžbe (iz specifikacije: kreirana, u obradi, u letu,
/// isporučena, odbijena, otkazana, vraćena).
/// Brojevi su eksplicitni da se sačuvani podaci ne pomjere kad se doda novo stanje.
/// </summary>
public enum OrderState
{
    Created = 0,     // kreirana
    Processing = 1,  // u obradi (saga je počela, dron još nije poletio)
    InFlight = 2,    // u letu (poslije pivota)
    Delivered = 3,   // isporučena
    Rejected = 4,    // odbijena (npr. nema sredstava, nema drona, odredište je baza)
    Cancelled = 5,   // otkazana (npr. oluja prije pivota, korisnik otkazao)
    Refunded = 6     // vraćena (oluja poslije pivota, novac vraćen)
}
