using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Models;

/// <summary>
/// Stanje drona (iz specifikacije: slobodan, dodijeljen, u letu, povratak).
/// Dron je u tačno jednom stanju (invarijanta 2).
/// </summary>
public enum DroneState
{
    Free = 0,      // slobodan: u bazi, može dobiti narudžbu
    Assigned = 1,  // dodijeljen: rezervisan za narudžbu, još nije poletio
    InFlight = 2,  // u letu: poslije polijetanja (pivot), nosi paket
    Returning = 3  // povratak: leti nazad do baze, nije slobodan dok ne sleti
}
