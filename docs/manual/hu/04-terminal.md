# 4. A terminál

## Fülek

Minden kapcsolat saját fülön nyílik. A fül jobb klikkes menüjében: újracsatlakozás, duplikálás (újabb fül ugyanarra a gépre), átnevezés, szín, fájlok, AI-segéd, keresés, osztott nézet, a többi fül vagy minden fül bezárása.

- A fülek **húzással** átrendezhetők, vagy Ctrl+Shift+PageUp / PageDown.
- Váltás: Ctrl+Tab, Ctrl+Shift+Tab.
- Ha több fül bezárásakor van közöttük csatlakozott, a program egyszer rákérdez.

## Osztott nézet

*Terminál → Osztás jobbra / lefelé* (Ctrl+Shift+S): egy fülön belül két terminál egymás mellett vagy alatt. Ha ugyanarra a gépre nyitod, a második terminál a meglévő kapcsolatot használja (új belépés nélkül, egy második shellt nyit). Más mentett kapcsolat is választható. Ha egymás melletti nézetben a jobb oldali terminálnál megnyitod a fájlpanelt, az mindkét terminálból arányosan veszi el a helyet.

## Több fülre gépelés

*Terminál → Több fülre gépelés* (Ctrl+Shift+B): a kijelölt fülekre egyszerre megy minden leütés – például több szerveren ugyanaz a parancs. Bekapcsolt állapotban a beillesztés mindig rákérdez, mert minden kijelölt fülön lefuthat.

## Vágólap

PuTTY-szerű működés:
- **kijelölés = másolás**;
- **jobb klikk = beillesztés**;
- billentyűvel: Ctrl+Shift+C és Ctrl+Shift+V (a Ctrl+C így megmarad a shellnek).

**Biztonsági szűrők beillesztéskor:**
- A rejtett vezérlőkaraktereket (például ESC) a program kiszűri és szól róla, mert ezekkel egy ártatlannak látszó beillesztés parancsot futtathatna.
- **Többsoros** szöveg beillesztése előtt rákérdez, mert a legtöbb shell a sorokat azonnal lefuttatja. A kérdés alján a *Ennél a kapcsolatnál ne kérdezze többet* pipával kikapcsolható; visszakapcsolni a kapcsolat beállításainál lehet (*Rákérdez többsoros beillesztés előtt*). Az összes kapcsolatra: *Eszközök → Rákérdezés többsoros beillesztés előtt*.
- Több fülre gépelésnél és kiszűrt vezérlőkarakternél a kérdés mindig megjelenik.

## Linkek

Ha a szerver kattintható linket ír ki, a program nem nyitja meg magától: rákérdez, és csak `http` / `https` címet nyit meg, a rendszer böngészőjében.

## Keresés

*Terminál → Keresés a terminálban* (Ctrl+Shift+F). Enter: következő, Shift+Enter: előző, Esc: bezárás. A kijelölt szöveg (ha egysoros) automatikusan a keresőbe kerül.

## Megjelenés

- *Nézet → 🎨 Megjelenés*: betűtípus, betűméret, kurzor alakja és villogása, színséma (11 közül, vagy a világos / sötét módot követő).
- Betűméret menet közben: *Terminál → Nagyobb / Kisebb betű*.
- *Nézet → Téma*: világos, sötét vagy a rendszert követő.
- *Nézet → Elrendezés*: Fluent, Kártyás, Kompakt, Klasszikus (újraindítás után érvényes).
- *Nézet → Nyelv*: magyar vagy angol.

## Gyorsbillentyűk

A gyorsbillentyűk Ctrl+Shift-tel működnek, így a Ctrl+W, Ctrl+T és társaik eljutnak a shellhez. Mind átállítható: *Súgó → Gyorsbillentyűk* (rákattintasz, lenyomod az új kombinációt; ütközést jelez).

| Művelet | Alapérték |
| --- | --- |
| Új kapcsolat | Ctrl+Shift+N |
| Gyors csatlakozás | Ctrl+Shift+T |
| Fül duplikálása | Ctrl+Shift+D |
| Fül bezárása | Ctrl+Shift+W |
| Újracsatlakozás | Ctrl+Shift+R |
| Következő / előző fül | Ctrl+Tab / Ctrl+Shift+Tab |
| Fül balra / jobbra | Ctrl+Shift+PageUp / PageDown |
| Osztott nézet | Ctrl+Shift+S |
| Fájlok | Ctrl+Shift+E |
| AI-segéd | Ctrl+Shift+A |
| Keresés | Ctrl+Shift+F |
| Több fülre gépelés | Ctrl+Shift+B |
| Másolás / beillesztés | Ctrl+Shift+C / Ctrl+Shift+V |
