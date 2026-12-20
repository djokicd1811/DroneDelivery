namespace Models;

/// <summary>Razlog neuspjeha operacije. Ide u odgovore servisa i u razlog narudžbe.</summary>
public enum ErrorCode
{
    None = 0,
    InsufficientFunds = 1,   // korak 1: nema dovoljno raspoloživog stanja
    NoFreeDrone = 2,         // korak 2: nema slobodnog drona u zoni odredišta
    SlotTaken = 3,           // korak 3: par (sektor, slot) je zauzet
    SectorClosed = 4,        // korak 3 ili 5: sektor je zatvoren
    InvalidDestination = 5,  // van mreže ili sektor baze
    NotFound = 6,
    InvalidState = 7,        // operacija nije dozvoljena u trenutnom stanju
    InjectedFailure = 8      // namjerni otkaz iz testnog režima (O2)
}