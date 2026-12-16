# 7. Kitűzött parancsok

A jobb oldali panelen a saját parancsaid vannak – azok, amikre időnként szükség van, de mindig elfelejtődnek.

## Használat

- **Kattintás:** a parancs beíródik az aktív terminálba, de **Enter nélkül** – te olvasod el és te indítod.
- **Jobb klikk:** *Beírás a terminálba*, *Futtatás (beírás + Enter)*, másolás, szerkesztés, törlés.
- Új parancs: *Eszközök → + Új parancs*, vagy jobb klikk a panelen.
- A parancsok mappákba rendezhetők; a mappák becsukhatók, az állapotukat a program megjegyzi.
- A **Csak az aktív géphez tartozók** pipával csak azok a parancsok látszanak, amelyek az aktív fül kapcsolatához tartoznak.

## Változók

A parancsba írt változókat a program kitölti, amikor a parancsot használod:

| Változó | Értéke |
| --- | --- |
| `{host}` `{port}` `{user}` `{name}` | Az aktív fül kapcsolatának címe, portja, felhasználója, neve |
| `{date}` `{time}` | A mai dátum és a pontos idő |
| `{?Kérdés}` | Használatkor rákérdez (például `{?Felhasználónév}`) |
| `{?Kérdés=alapérték}` | Rákérdez, előre kitöltött értékkel |
| `{{host}}` | Szó szerint `{host}` (nem tölti ki) |

Minden más kapcsos zárójeles szöveg érintetlen marad, így például az `awk '{print $1}'`, a `${HOME}` vagy a `find -exec {} \;` úgy megy át, ahogy beírtad.

Példa: `journalctl -u {?Szolgáltatás=nginx} --since "{date}"`

## Melyik kapcsolatnál látszik

Egy parancs megjelenhet mindenhol, vagy csak kiválasztott kapcsolatoknál, illetve mappáknál – így a Windows-szerveres parancsok nem keverednek a Linuxosokkal.
