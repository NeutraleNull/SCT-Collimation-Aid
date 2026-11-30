# Touch 'N' Stars-Seite für SCT-Kollimation

[English](README.md) · **Deutsch**

Plugin-Seite für [Touch 'N' Stars](https://github.com/Touch-N-Stars/Touch-N-Stars) (TNS), mit der sich die Kollimationsmessung des N.I.N.A.-Plugins [SCT-Kollimation](../README.de.md) vom Tablet oder Handy am Teleskop bedienen lässt: Start/Stopp, Ablauf (Automatisch/Manuell) mit Phasenanzeige und Fortschritt, „Neu vermessen“, Wackelsperre („Teleskop ruhig“ / „Teleskop wackelt – Bild verworfen“), Live-Bild, Teleskop und Messart, Koma (als Länge des Koma-Schweifs, mit Toleranz), Bildfeldkippung, komafreier Punkt (klassisches SCT), Astigmatismus zum Rand (Werk), konstanter Astigmatismus (verspannte Optik), Koma-Unterschied der Fokusseiten (Spiegelshift), Mess-Assistent mit „Übernehmen“, die Drehungen der drei Fangspiegelschrauben (↻ festziehen / ↺ lösen, in Grad) und eines Kamera-Tilters, Aufnahme-Einstellungen (Defokus, Belichtung, Binning, Ablauf) und das Überschreiben der Optikwerte.

## Wie die Anbindung funktioniert

- TNS ist eine Web-App (Vue 3, Pinia, Tailwind, Capacitor), ausgeliefert von einem eigenen N.I.N.A.-Plugin auf Port 5000.
- TNS hat **keinen Laufzeit-Mechanismus für fremde Plugins**: Erweiterungen sind Ordner unter `src/plugins/<id>/` im TNS-Repo, die beim Bauen eingesammelt werden. Integrationen anderer N.I.N.A.-Plugins sind Seiten im TNS-Repo, die deren Schnittstelle aufrufen.
- Vorbild ist **Perihelion**: Das Fremd-Plugin betreibt einen eigenen HTTP-Server (Port 1899), TNS ruft ihn direkt auf. SCT-Kollimation macht es genauso: eigener Server auf **Port 1892** mit CORS, Host = der Rechner, mit dem TNS verbunden ist (Port in der Seite änderbar). Newton- und RC-Plugin nutzen 1890 und 1891, alle drei können nebeneinander laufen.
- Die N.I.N.A. *Advanced API* bietet keine dokumentierte Erweiterungsschnittstelle für Fremd-Plugins – deshalb der eigene Port. Das Plugin sendet zusätzlich je Bild das WebSocket-Ereignis `SCT-COLLIMATION-RESULT` über die Advanced API (siehe Plugin-README). Die Seite nutzt es bewusst **nicht**: Der WebSocket-Dienst von TNS (`websocketChannelService`) hat nur einen einzigen Nachrichten-Callback, den der Haupt-Store belegt; eine Plugin-Seite müsste ihn umbiegen. Der eigene SSE-Strom liefert ohnehin den vollständigen Status.
- **Sprache:** Die Seite fragt `status` und `events` mit `?lang=de` (TNS auf Deutsch) bzw. `?lang=en` (alle anderen Sprachen) ab; so kommen Statuszeile und Zahlen im passenden Format. Die Tipps des Assistenten übersetzt die Seite selbst aus `tip.id` und `tip.params` (`plugins.sctCollimation.tips.<id>`); kennt sie eine ID nicht (neueres Plugin), zeigt sie `tip.text` vom Plugin. Texte mit einer Bedingung haben Varianten: `.out`/`.in` nach `params.outwards`, `.edge`/`.plain` nach `params.edge`, `.shift`/`.plain` nach `params.shift`. Die Tipp-Texte in den Locale-Dateien sind aus den Texten des Plugins (`AdvisorTexts` in `nina/src/CollimationSCT.Core/Advisor.cs`) mit `experiments/tns_locales.mjs` erzeugt und wortgleich.

Schnittstelle: siehe [HTTP-Schnittstelle im Plugin-README](../README.de.md#http-schnittstelle-tablet-browser).

## Inhalt

| Datei | Zweck |
|---|---|
| `src/plugins/sct-collimation/plugin.json` | Metadaten (Format wie `src/plugins/plugins.md` in TNS) |
| `src/plugins/sct-collimation/index.js` | Route und Navigation (Muster wie `plugins/cone-error`) |
| `…/components/CollimationIcon.vue` | Symbol: Schmidtplatte mit Fangspiegelhalter und seinen drei Schrauben |
| `…/utils/collimationClient.js` | HTTP-Client, Port einstellbar (Standard 1892) |
| `…/store/collimationStore.js` | Pinia-Store: Server-Sent Events, Rückfall auf Polling alle 2 s; Befehle inkl. `remeasure` |
| `…/views/CollimationView.vue` | die Seite |
| `locales/en.sctCollimation.json`, `de.sctCollimation.json` | Texte für `plugins.sctCollimation`, darunter `tips.*` (Assistent), `phase.*`, `stability.*`, `areas.*`, `types.*` |

Die Seite nutzt nur Stil-Klassen aus TNS (`tns-card`, `tns-btn-primary`, `tns-btn-secondary`, `tns-input`, `min-h-touch`, `text-content*`, `bg-status-*`, `bg-accent-action`).

## Einbau in Touch 'N' Stars

1. TNS forken und klonen, dann `npm ci` (Node 22).
2. `src/plugins/sct-collimation/` aus diesem Ordner nach `src/plugins/` kopieren.
3. Die Texte aus `locales/en.sctCollimation.json` als `plugins.sctCollimation` in `src/locales/en.json` einfügen, ebenso `de.json`. Englisch ist Pflicht; weitere Sprachen fallen auf Englisch zurück oder lassen sich mit den TNS-Skripten (`add-locale-entry*.js`) ergänzen.
4. `npm run generate-plugins`, dann die Prüfungen aus TNS' CONTRIBUTING.md: `npm run lint`, `npm run typecheck`, `npm run test:run`, `npm run format:check`, `npm run build`.
5. Lokal testen: `npm run serve` mit laufendem N.I.N.A., aktivem Plugin SCT-Kollimation und freigegebenem Port 1892; unter Einstellungen → Plugins aktivieren.
6. Upstream-PR: vorher ein Issue oder eine Diskussion bei TNS eröffnen, CHANGELOG unter `Unreleased` ergänzen, Conventional Commits verwenden.

## Noch offen

- Die Seite ist noch **nicht im TNS-Build** gelaufen (Lint, Typecheck, Tests, Build) und noch nicht gegen das Plugin.
- Der Host wird aus `getUrls().PLUGINSERVER_URL` abgeleitet – mit den TNS-Maintainern abzustimmen (Alternative: eigene Konstante wie `PERIHELION_PORT` in `src/services/api/core.js`).
- PINS-Modus (Linux-NINA-Klon) ist nicht vorgesehen (`isPins: false`).
- Weitere Sprachen: `tips.*` und die übrigen Texte nach `src/locales/<lang>.json` übernehmen (sonst Englisch). Die Zahlen in `tip.params` kommen auf Deutsch mit Komma, sonst mit Punkt.
- Die Advanced-API-Ereignisse werden nicht genutzt (siehe oben); falls TNS einmal mehrere WebSocket-Listener erlaubt, könnte die Seite `SCT-COLLIMATION-RESULT` statt SSE verwenden.
- Sicherheit: Die Schnittstelle hat keine Authentifizierung – jeder im LAN kann eine Messung starten und damit den Fokussierer bewegen.
