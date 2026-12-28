<p align="center"><img src="docs/logo.png" width="128" alt="OXYN"></p>

<h1 align="center">OXYN</h1>

<p align="center">
Widgets de bureau pour Windows, Nintendo Switch transformée en stream deck USB, et mode console pour la télévision.<br>
<a href="README.md">English</a> · <b>Français</b>
</p>

---

OXYN est une application Windows (WPF, .NET 8) en quatre parties :

- **Des widgets de bureau**, rattachés au bureau sous les fenêtres, comme des icônes : surveillance du matériel, audio,
  lecture en cours, horloge, calendrier, météo, consommation électrique, raccourcis, barre de recherche et quota Claude.
- **Une Switch utilisée comme second écran.** Avec le payload SwitchDeck, une Nintendo Switch branchée en USB-C devient
  un écran tactile 1280×720. Le PC dessine les widgets et les tuiles, la Switch les affiche et renvoie le tactile.
  Les tuiles peuvent piloter OBS Studio, Twitch et Voicemod, et lancer des plugins.
- **Le mode console** : jouer à ses jeux PC sur une télévision, avec une interface de salon pilotée à la manette.

> L'interface est en français.

Dernière version : [V2.12.1](https://github.com/Maelcieur/OXYN/releases/tag/V2.12.1).

## Sommaire

- [Nouveautés de la 2.12.1](#nouveautés-de-la-2121)
- [Captures d'écran](#captures-décran)
- [Installation](#installation)
- [Paramètres](#paramètres)
- [Modules](#modules)
- [Île](#île)
- [Compatibilité](#compatibilité)
- [Module Switch (SwitchDeck)](#module-switch-switchdeck)
- [Applications connectées (stream deck)](#applications-connectées-stream-deck)
- [Mode console](#mode-console)
- [Plugins et packs d'icônes](#plugins-et-packs-dicônes)
- [Compilation](#compilation)
- [Arborescence du dépôt](#arborescence-du-dépôt)
- [Données](#données)
- [Dépannage](#dépannage)
- [Licences et crédits](#licences-et-crédits)

## Nouveautés de la 2.12.1

- **Style des barres choisi dans l'île** : clic droit sur une barre, ou crayon › **Barres**, puis un des sept dessins avec aperçu.
- **Boutons de sortie audio** : même taille et même dessin que les autres boutons de l'île ; l'icône de la sortie active est en couleur.
- **Pourcentages du volume** dans le widget Volume par application, pour toutes les formes ; ils sont plus lisibles dans l'île.

Depuis la 2.12.0 :

- **Boutons de sortie audio dans l'île** : un bouton par sortie (casque, enceintes, télé…) avec son icône ; un clic change de
  sortie. Clic droit pour changer l'icône ou sa couleur, ou masquer une sortie. Ils remplacent une fois, au premier démarrage,
  le widget Sortie audio des pages de l'île ; le widget peut être remis.
- **Nouvelles barres de volume** : épaisse, blocs, égaliseur, néon, points et onde, pour l'île (**Île › Pages › Style des
  barres**) et le widget Volume par application (**Forme du volume**), qui gagne aussi une colonne épaisse.
- **Corrigé** : les barres de volume verticales affichent leur dégradé au lieu d'une seule couleur.

Depuis la 2.11.2 :

- **Animations limitées à 60 images par seconde** : sur un écran à 120 Hz ou plus, les widgets animés, comme le disque qui
  tourne, ne se redessinent plus à la fréquence de l'écran.

Depuis la 2.11.1 :

- **Écran de la Switch plus léger** : chaque widget est dessiné seul, uniquement quand il change, au lieu de redessiner tout
  l'écran à chaque image. Sur notre PC de test, OXYN passe d'environ 32 % à 10 % d'un cœur du processeur sur une page chargée.
- **Rien n'est dessiné** quand l'écran de la Switch est éteint par inactivité.
- **Images par seconde** : le maximum est maintenant de 15 (**Switch › Appareil**).

Depuis la 2.11.0 :

- **Éditeur de widget réorganisé** : chaque réglage a une seule place. **Contenu** est ce que le widget affiche, **Carte** son
  fond, son contour, son ombre et sa taille, **Tous les éléments** le style commun, puis chaque élément avec ses textes et ses
  boutons en dessous.
- **Deux fois moins de réglages à l'écran** : les doublons ont disparu et les réglages encore sans effet restent cachés.
- **Batterie de la souris** : une souris en veille garde son dernier pourcentage dans le widget, l'île et sur la Switch, même
  après un redémarrage d'OXYN. La vraie valeur revient environ 10 secondes après la souris.
- **Pages de paramètres** : les transitions entre pages sont dans **Switch › Appareil** ; le verrouillage des widgets est
  seulement en bas du menu.

Le payload de la Switch ne change pas (protocole v8) : inutile de recopier `switchdeck.bin` depuis la 2.9.0 ou une version suivante.
Depuis une version plus ancienne, copiez-le sur la carte SD.

L'île, les coins de l'écran arrondis et le redimensionnement des widgets sont arrivés avec la
[2.10.0](https://github.com/Maelcieur/OXYN/releases/tag/V2.10.0).
Liste complète : [release V2.12.1](https://github.com/Maelcieur/OXYN/releases/tag/V2.12.1).

## Captures d'écran

<table>
  <tr>
    <td width="30%" valign="top"><img src="docs/bureau.jpg" alt="Widgets sur le bureau"><br><sub>Widgets sur le bureau</sub></td>
    <td valign="top"><img src="docs/switch-materiel.jpg" alt="OXYN sur une Nintendo Switch"><br><sub>La Switch branchée en USB-C : matériel, horloge et sortie audio en direct</sub></td>
  </tr>
</table>

**Île**

![Île repliée et dépliée](docs/ile.png)<br><sub>Repliée avec le morceau en cours et le visualiseur, puis dépliée sur la page des commandes</sub>

**Sur la Switch**

| | |
|---|---|
| ![Modules sur la Switch](docs/switch-materiel.jpg)<br><sub>Températures, disque, réseau, RAM, CPU, GPU, Voicemod, horloge, tuiles de verre, sortie audio</sub> | ![Musique sur la Switch](docs/switch-musique.jpg)<br><sub>Lecture en cours, visualiseur, Voicemod, sortie audio</sub> |
| ![Tuiles sur la Switch](docs/switch-tuiles.jpg)<br><sub>Tuiles façon Stream Deck : plaque texturée, boutons de verre en creux</sub> | ![Météo sur la Switch](docs/switch-meteo.jpg)<br><sub>Météo, horloge à volets, qualité de l'air, calendrier, lune, quota Claude, barres de capteurs</sub> |

**Mode console**

| | |
|---|---|
| ![Mode console sur la télé](docs/console-zelda.jpg)<br><sub>L'interface TV : jaquettes, onglets de plateformes, temps de jeu et aides manette</sub> | ![Thème rouge](docs/console-rouge.jpg)<br><sub>Description d'un jeu et thème à fond animé</sub> |
| ![Thème or](docs/console-or.jpg)<br><sub>Chaque thème change les couleurs, le fond et l'illustration des jeux</sub> | ![Réglages du mode console](docs/parametres-console.png)<br><sub>Réglages du mode console (ancienne disposition de la fenêtre)</sub> |
| ![Jaquettes 3D](docs/console-jaquettes-3d.jpg)<br><sub>Jaquettes 3D : jeux rangés de dos, le jeu choisi sort dans le boîtier de sa plateforme</sub> | ![Jaquettes 3D et thèmes](docs/console-jaquettes-3d-themes.jpg)<br><sub>Panneau des thèmes : aperçu en direct, Y active ou coupe les jaquettes 3D</sub> |

**Paramètres** (ces captures montrent une ancienne disposition de la fenêtre ; le contenu est désormais dans le menu en dix entrées)

| | |
|---|---|
| ![Page Switch](docs/parametres-switch.png)<br><sub>Switch : aperçu en direct, pages, inspecteur de tuile et éditeur d'icônes</sub> | ![Inspecteur de widget](docs/parametres-switch-widget.png)<br><sub>Inspecteur d'un widget sélectionné dans l'aperçu</sub> |
| ![Joy-Con](docs/parametres-joycon.png)<br><sub>Vue des manettes : une action par bouton</sub> | ![Modules](docs/parametres-modules.png)<br><sub>Choix des modules</sub> |
| ![Personnaliser](docs/personnaliser-module.png)<br><sub>Personnalisation d'un module avec aperçu cliquable</sub> | ![Applications connectées](docs/parametres-applications.png)<br><sub>Applications connectées : OBS Studio, Twitch, Voicemod</sub> |
| ![Alertes](docs/parametres-alertes.png)<br><sub>Alertes : températures, batterie de la souris, quota Claude</sub> | ![Général](docs/parametres-general.png)<br><sub>Réglages généraux</sub> |

## Installation

1. Téléchargez **OXYN.zip** depuis la [dernière release](https://github.com/Maelcieur/OXYN/releases/latest) et extrayez-le.
2. Lancez **OxynSetup.exe**. Il remplace toute version précédente et conserve vos réglages.
3. Facultatif : cochez « Tous les capteurs » pour lire la température du processeur, les capteurs de la carte mère et
   les ventilateurs (voir [Compatibilité](#compatibilité)).
4. Pour la Switch, copiez `switchdeck.bin` (joint à la release) dans `sd:/bootloader/payloads/`
   (voir [Module Switch](#module-switch-switchdeck)).

Les versions installées à partir de la 2.6.0 se mettent à jour seules : **Paramètres → Système → Mises à jour**. OXYN
vérifie la dernière release publiée sur GitHub, contrôle l'empreinte SHA-256 et la signature ECDSA de l'installateur,
l'installe par-dessus la version actuelle (réglages conservés) puis redémarre. Une release sans signature valide n'est
jamais installée automatiquement : OXYN propose d'ouvrir la page de la release.

Arguments de ligne de commande : `--settings` ouvre les Paramètres ; `--no-first-run` (ou `OXYN_SKIP_FIRST_RUN=1`)
saute la fenêtre de connexions du premier lancement (instances de test automatisées). Lancer OXYN alors qu'il tourne
déjà ouvre ses Paramètres.

## Paramètres

La fenêtre des Paramètres a un menu en dix entrées et une recherche dans tous les réglages.

| Entrée | Contenu |
|---|---|
| **Thème** | Thèmes prêts à l'emploi (9 intégrés, dont « Edge noir »), couleurs, polices, style de base, coins de l'écran arrondis |
| **Widgets** | Choix des modules, un éditeur par widget (contenu, carte, éléments, aperçu en direct), prix de l'électricité, ville, agendas |
| **Île** | L'île : forme, comportement, indicateurs, pages, apparence |
| **Switch** | Trois vues : **Écran** (pages et tuiles), **Manettes** (Joy-Con), **Appareil** (luminosité, FPS, veille) |
| **Mode console** | Thèmes et intro, jeux et émulateurs, codes de triche, télévision et sortie audio, manette |
| **Notifications** | Alertes : température du processeur et de la carte graphique, batterie de la souris, quota Claude |
| **Comptes** | Applications connectées (OBS Studio, Twitch, Voicemod), SteamGridDB, CheatSlips, Google TV, agendas |
| **Plugins** | Plugins installés, catalogue GitHub, approbation et permissions |
| **Profils** | Enregistrer, exporter et importer des profils (`.oxynprofile`) |
| **Système** | Démarrage avec Windows, mises à jour, performances, raccourcis clavier, éléments masqués, réinitialisation, confidentialité |

- **Styles en cascade** : thème, puis module, puis élément. Un badge indique d'où vient chaque valeur et ↺ revient à la
  valeur héritée. Couleurs, polices, tailles (en points) et opacités (en %) fonctionnent partout de la même façon.
- **Éditeur** : la liste à gauche, l'aperçu en direct au milieu, les réglages à droite. Chaque réglage a une seule place :
  **Contenu** (ce que le widget affiche), **Carte** (fond, contour, ombre, taille), **Tous les éléments** (style commun), puis
  chaque élément avec ses textes en dessous. **+ Ajouter** crée une forme puis une lecture ; les éléments
  peuvent être dupliqués, masqués et réaffichés. Ctrl+Z et Ctrl+Y annulent et rétablissent.
- **Apparence propre sur la Switch** : option par widget ; sinon la Switch suit l'apparence du bureau.
- **Profils** : quatre cases « Inclure » choisissent ce qu'un profil emporte. Les comptes, l'agenda, la ville de la
  météo, les tuiles et les Joy-Con ne sont jamais exportés.
- **Sur le bureau** : déplacez les widgets à la souris (aimantation ; Alt pour déplacer librement) et
  redimensionnez-les par leur coin en bas à droite. Un **clic droit**
  permet de personnaliser un widget, verrouiller les positions ou le masquer. Un clic ouvre l'outil associé : CPU, GPU et
  RAM ouvrent le Gestionnaire des tâches, Réseau ouvre les paramètres réseau, Disque ouvre le lecteur cliqué, le
  calendrier ouvre le jour ou le rendez-vous.

## Modules

| Id | Module | Source des données |
|---|---|---|
| `cpu`, `gpu`, `ram` | Processeur, carte graphique, mémoire | Pont de capteurs (LibreHardwareMonitor + PawnIO), sinon LibreHardwareMonitor dans OXYN |
| `network` | Débit réseau ; en option : ping (gigue, pertes), liaison Wi-Fi ou câble, IP locale et publique | Compteurs des interfaces réseau, ping, [ipify](https://www.ipify.org) pour l'IP publique (désactivée par défaut) |
| `disk` | Lecteurs | `DriveInfo` |
| `media` | Lecture en cours : 4 dispositions, barre de temps, aléatoire et répétition, pochette en disque ou vinyle qui tourne | API Windows.Media.Control (Spotify, navigateurs, VLC…) |
| `volumemixer` | Volume par application | Core Audio (NAudio) |
| `audio` | Sortie audio | Core Audio + IPolicyConfig |
| `mouse` | Batterie de la souris Logitech | HID++ 2.0 (HidSharp) |
| `power` | Coût électrique en € | Puissance mesurée du GPU, CPU estimé, journal d'événements Windows pour l'historique |
| `claude` | Quota d'utilisation de Claude | Jeton de Claude Code (lecture seule) |
| `visualizer` | Visualiseur audio | Capture de la sortie audio (NAudio) |
| `clock` | Un seul module d'horloge à quatre styles (cases colorées, cadran rond, numérique, à volets) ; date, secondes, affichage 12 h et fuseau horaire en options | Horloge système |
| `calendar` | Calendrier du mois avec agenda : événements, rappels, prochains rendez-vous ; import `.ics` et abonnements | Horloge système, `agenda.json`, fichiers ou adresses `.ics` |
| `weather` | Météo, prévisions de 1 à 7 jours ou heure par heure, icônes animées | [Open-Meteo](https://open-meteo.com) (gratuit, sans compte) |
| `moon` | Phase de la Lune : vraie image de la Lune ombrée selon la phase, nom, illumination, prochaines phases, lever et coucher | Calcul hors ligne (termes de Meeus, à quelques heures près) |
| `sun` | Lever et coucher du soleil : trajectoire, heures, durée du jour, prochain événement, crépuscules, heure dorée | Open-Meteo, même ville que la météo |
| `airquality` | Qualité de l'air (indice européen ou américain, PM2,5, PM10, NO₂, O₃, pollens, courbe d'évolution) | Open-Meteo, même ville que la météo |
| `temperatures` | Courbes de toutes les températures choisies (CPU, GPU, barrettes mémoire, carte mère, SSD…) sur un même graphique | Pont de capteurs (LibreHardwareMonitor + PawnIO) |
| `sensorbars` | Barres pour n'importe quel capteur (températures, charges, RAM, VRAM, ventilateurs…) | Pont de capteurs (LibreHardwareMonitor + PawnIO) |
| `searchbar` | Barre de recherche (bureau uniquement) : moteurs intégrés ou ajoutés, suggestions, favoris, commandes `/xxx` | Moteur choisi ; favoris de Chrome, Edge, Brave, Opera ou saisis à la main |
| `shortcuts` | Barre de raccourcis | `shortcuts.json` |

Les nouveaux modules sont masqués tant qu'on ne les active pas. Les anciens modules `tileclock` et `analogclock` sont
convertis automatiquement en module `clock`.

- **Horloge** : quatre styles, chiffres centrés sur leur forme réelle.
- **Lecture en cours** : dispositions Compact, Bandeau (grande pochette), Vinyle (disque qui tourne, pochette en
  étiquette) ou Pochette (pochette dont le disque sort) ; barre de temps fine, épaisse ou segmentée (clic pour se
  déplacer) ; boutons avec ou sans fond ; halo coloré tiré de la pochette. Pochette, titre, barre de temps et boutons
  se déplacent.
- **Réseau** : sous le graphique de débit, lignes facultatives pour le ping (vert, orange ou rouge selon la qualité),
  la gigue et les pings perdus, la liaison (Wi-Fi avec nom du réseau et signal, ou câble, et sa vitesse) et les adresses
  IP. Le ping est mesuré toutes les 5 secondes ou plus, réglable.
- **Courbes** (températures, réseau) : lissées, défilant en continu, sur une durée de 5 secondes à 2 minutes.
- **Barres de capteurs** : choisissez n'importe quelle lecture, une barre chacune ; barres segmentées, pleines ou en
  dégradé, couleur par barre, lueur, couleur d'alerte au-delà d'un seuil.
- **Barre de recherche** : un module sans carte (glissez la barre pour la déplacer, cliquez pour taper). Entrée lance la
  recherche avec le moteur choisi ou ouvre l'adresse saisie ; la pastille de gauche change de moteur (Google, Bing,
  DuckDuckGo, Brave, Ecosia, Qwant, YouTube, plus vos propres moteurs : un nom et une URL avec `{texte}`, ou des sites
  prêts à l'emploi comme Wikipédia, Amazon, GitHub). Les suggestions de recherche sont désactivées par défaut. Les
  favoris se choisissent dans Chrome, Edge, Brave ou Opera, ou se saisissent à la main. Commandes `/xxx` : aucune par
  défaut, ajoutez celles que vous voulez (résumer, traduire, expliquer… envoyées au Mode IA de Google, ou correction
  orthographique hors ligne).
- **Alertes** : température du processeur et de la carte graphique, batterie de la souris, quota Claude.
- **Fraîcheur** : les lectures périmées (météo hors ligne, erreur de capteur) sont signalées. Une souris en veille
  garde son dernier pourcentage jusqu'à son retour.
- **Pause** : les widgets se mettent en pause quand la session est verrouillée ou que le PC s'endort (minuteries,
  ping, capture audio, animations).
- **Écrans** : placement correct avec un écran à gauche ou au-dessus, et quand un écran est débranché ; DPI par écran.

## Île

Une barre en haut de l'écran, en encoche collée au bord ou en pastille flottante. Elle est activée par défaut et se
désactive dans **Paramètres → Île**.

- **Repliée** : heure, date, morceau et pochette, visualiseur, météo, batteries, volume, réseau, n'importe quel capteur…
  à gauche, au milieu et à droite. Sa largeur reste fixe quand les valeurs changent.
- **Dépliée** au survol ou au clic : des pages avec leur icône. Le crayon permet d'ajouter, déplacer, redimensionner ou
  retirer des éléments, de choisir les petites icônes et d'ajouter des pages (**+**).
- **Éléments** : Wi-Fi, Bluetooth, son, micro, veille, verrouillage, écran éteint, mode sombre, volume général, une
  réglette par application, luminosité, recherche web et d'applications, raccourcis, minuteur, alertes, et la plupart des widgets.
- **Sorties audio** : un bouton par sortie, avec son icône, son nom et sa couleur, communs avec le widget Sortie audio.
- **Style des barres** : sept dessins pour le volume, la luminosité et le volume des applications.
- **Messages brefs** : nouveau morceau, volume, sortie audio, alertes.
- Elle s'efface devant les vrais jeux et vidéos en plein écran, et en mode console.

## Compatibilité

La plupart des lectures fonctionnent sur n'importe quel PC Windows 10/11 sans rien configurer : charge du processeur,
mémoire, réseau, lecteurs et carte graphique (NVIDIA, AMD ou Intel). Quelques exceptions :

- **Température du processeur, carte mère, ventilateurs, mémoire** : cochez l'option « Tous les capteurs » dans
  l'installateur (une demande d'administrateur). Elle installe le pilote PawnIO et le pont de capteurs, une tâche
  planifiée lancée à l'ouverture de session, sans fenêtre. Le pont est installé depuis une copie vérifiée (empreintes SHA-256).
- **Batterie de la souris** : souris Logitech compatibles HID++ uniquement.
- **Ventilateurs** : ceux de la carte graphique sont lus sans configuration ; ceux de la carte mère (processeur,
  boîtier) via le pont de capteurs. Les ventilateurs branchés sur un hub ou un contrôleur RGB ne sont lus que si ce
  contrôleur est pris en charge.

## Module Switch (SwitchDeck)

Le dossier [`payload/`](payload) contient un payload bare-metal lancé depuis [hekate](https://github.com/CTCaer/hekate).
Une fois lancé, la Switch attend OXYN sur son port USB-C. OXYN 2.12.1 utilise le **protocole v8** et refuse les payloads
plus anciens.

**Installation** : copiez `switchdeck.bin`, fourni dans la release, dans `sd:/bootloader/payloads/` et lancez-le depuis
hekate (*Payloads*). Windows installe tout seul le pilote WinUSB (descripteurs Microsoft OS).

> Le payload s'exécute directement sur le matériel. Il ne touche ni à la NAND ni au système de la console,
> mais utilisez-le à vos risques.

![Modules sur la Switch](docs/switch-materiel.jpg)

**Pages et tuiles**
- Pages de modules et de tuiles (applications, liens, raccourcis clavier, commandes, coupure haut-parleur et micro,
  OBS Studio, Twitch, Voicemod, plugins).
- Le widget **Tuiles de la page** peut avoir ses propres sous-pages, indépendantes des pages plein écran. Dans
  l'inspecteur d'une tuile, choisissez **Page du widget → Nouvelle page**, puis ajoutez les actions **Page précédente**
  et **Page suivante** depuis la bibliothèque pour naviguer. Chaque tuile flèche peut aussi être associée à un bouton de Joy-Con.
- Actions système dans la bibliothèque : extinction en RCM, ou relance de hekate depuis `bootloader/update.bin` ou
  `payload.bin`. Celles-ci, les commandes administrateur et les publications Twitch demandent un second appui.
- Balayage entre les pages, curseurs tactiles, boutons VOL± pour le volume de Windows.
- Transitions de page : aucune, glissement, fondu, glissement et fondu ou zoom, avec durée et accélération.

**Apparence**
- **Boutons de verre 3D** qui s'enfoncent au toucher, ou tuiles plates ; fond transparent possible. En style verre, les
  cases vides montrent des boutons vierges, comme les touches inutilisées d'un vrai Stream Deck.
- **Widget de tuiles façon Stream Deck** : fond arrondi facultatif (couleur ou texture ; une texture de grain noir est
  intégrée, et vous pouvez ajouter la vôtre), chaque bouton en creux dans son alvéole. La grille remplit le widget
  (jusqu'à 16 × 9).
- **Chaque page a son propre style** : taille des tuiles et des icônes, verre ou plat, noms, fond (couleur, image),
  horloge. « Appliquer ce style à toutes les pages » en un clic.
- **Tuile active** (micro coupé, en direct, scène active…) : couleur personnalisée et seconde icône, bouton qui reste enfoncé.

**Page de réglages Switch** (Paramètres → Switch)
- Aperçu en direct au milieu, aperçus des pages dessous, panneau de droite redimensionnable pour la bibliothèque
  d'actions et les réglages de la tuile ou de la commande Joy-Con sélectionnée. Cliquez ou glissez une action sur une
  tuile ; le menu de gauche peut se masquer (Ctrl+B).
- **Éditeur de disposition** : déplacez et redimensionnez modules et éléments dans l'aperçu, avec grille d'alignement et
  repères ; Ctrl+clic pour en sélectionner plusieurs. Placement fin : grille de 5 px, Alt pour placer librement,
  flèches (1 px, Maj : 10 px). Ctrl+Z annule. Des dispositions équilibrée, jeu, supervision et compacte servent de point de départ.
- **Inspecteur** : cliquez un widget dans l'aperçu pour modifier ses réglages Switch juste en dessous. Pour une tuile :
  taille d'icône propre et affichage du nom indépendant.

**Joy-Con**
- Les Joy-Con fixés sur la Switch (ou les commandes d'une Switch Lite) déclenchent des actions. Dans la vue
  **Manettes**, cliquez un bouton (ou déposez une action dessus) pour affecter une action de tuile, un changement de
  page, un saut direct vers une page, un curseur sur les tuiles ou le volume. Sticks : curseur de tuiles, volume, souris
  ou défilement ; ils peuvent être recalibrés. Les affectations sont communes à toutes les pages ou propres à l'une.
- Vibration au toucher.

**Appareil**
- **Mode nuit** : PC éteint, la Switch affiche une image et l'heure (horloge interne synchronisée par le PC). L'écran
  reste éteint jusqu'à la première image.
- Extinction de sécurité à 5 % de batterie ; mise en veille de l'écran après inactivité.
- Menu (VOL+ et VOL- pendant l'attente) : éteindre, redémarrer, retourner à hekate.
- PC éteint, les Joy-Con peuvent se recharger quand la Switch détecte une alimentation USB externe ; ils restent
  éteints sur batterie.

## Applications connectées (stream deck)

Dans **Paramètres → Comptes → Applications connectées**, **+ Ajouter une application** active OBS Studio, Twitch ou
Voicemod. Vous créez ensuite des tuiles de ce type depuis la bibliothèque d'actions de la page Switch. Les tuiles
affichent l'état en direct (scène active, diffusion ou enregistrement, mode actif, micro coupé…) et sont atténuées
tant que l'application n'est pas connectée.

| Application | Connexion | Actions de tuile |
|---|---|---|
| **OBS Studio** | Serveur WebSocket d'OBS 28+ (*Outils → Paramètres du serveur WebSocket*) : hôte, port, mot de passe | Changer de scène, diffusion, enregistrement et pause, caméra virtuelle, tampon de rediffusion et sauvegarde, couper une entrée audio, afficher/masquer une source, transition du Mode Studio |
| **Twitch** | « Se connecter à Twitch » : confirmez un code sur twitch.tv, aucun mot de passe dans OXYN (permissions minimales) | Clip (lien copié), marqueur, message de chat, publicité, modes du chat (lent, émotes seules, abonnés, followers), Mode Bouclier, titre, catégorie |
| **Voicemod** | Voicemod lancé sur le PC ; autorisez OXYN dans Voicemod la première fois | Changeur de voix, charger une voix, voix aléatoire, jouer un son de la soundboard, arrêter les sons, micro, Hear Myself, effet d'arrière-plan |

- **Saisie sur la Switch** : une tuile Twitch *message*, *titre* ou *catégorie* peut demander son texte à l'appui. Un
  clavier AZERTY s'ouvre alors sur la Switch, avec les émotes Twitch du compte et une recherche de catégorie avec
  jaquettes. Depuis le bureau, une petite fenêtre de saisie s'ouvre sur le PC.
- **Voicemod** : voix et sons se choisissent dans les listes de Voicemod et utilisent leur image comme icône de tuile.
- Le mot de passe OBS et les jetons Twitch sont chiffrés (DPAPI) et jamais exportés dans les profils.

## Mode console

Jouez à vos jeux PC sur une télévision reliée en HDMI, avec une interface de salon pilotée à la manette. Réglages dans
**Paramètres → Mode console**.

![Mode console sur la télé](docs/console-zelda.jpg)

- **Bascule** : les écrans du PC s'éteignent, seule la télé reste active et le son passe sur la télé (réglé une seule
  fois au départ, vous pouvez ensuite passer sur un casque ; les sorties Discord et Teams sont laissées de côté). Au
  retour, la disposition des écrans, les icônes du bureau, les widgets et les applications reviennent comme avant.
  Après un plantage, les écrans, les jeux en pause et les fenêtres réduites sont restaurés au démarrage suivant.
  Raccourci de secours : **Ctrl+Alt+Fin**.
- **Détection des jeux** : les jeux Steam, Epic, GOG et Game Pass sont trouvés au premier démarrage.
- **Interface TV** : jaquettes, fond animé, description, temps de jeu, batterie des manettes, 21 thèmes avec aperçu en
  direct (bouton Menu). **Jaquettes 3D** (réglage, ou **Y** dans le panneau des thèmes) : les jeux sont rangés de dos,
  et le jeu choisi sort dans un boîtier qui dépend de sa plateforme (tailles et couleurs génériques, sans logos).
- **Intro « Orbit »** avec sa propre bande-son. **A** pendant l'animation passe directement à « Bienvenue », **B** la saute.
- **Vrai temps de jeu** : Steam (`localconfig.vdf`) et émulateurs Switch (Eden / yuzu et dérivés, Ryujinx), sinon le
  compteur propre d'OXYN.
- **Jeux** : programme `.exe`, raccourci `.lnk` / `.url`, lien `steam://`, ou émulateur + ROM (préréglages pour Dolphin,
  PCSX2, DuckStation, PPSSPP, RPCS3, Cemu, Ryujinx, Eden / yuzu, Xemu, mGBA, RetroArch). Jaquettes et descriptions
  depuis Steam, ou SteamGridDB avec une clé gratuite. Le menu revient dès que le jeu se ferme. **Quitter** (X) ferme le
  jeu. Lancer un second jeu propose de reprendre ou de fermer le premier.
- **Retour au PC** demande confirmation et attend la fermeture du jeu avant de rebasculer l'affichage.
- **Menu Guide** (appui court sur le bouton Xbox en jeu) : batterie, temps de session et total, Reprendre, Triches,
  compteur FPS, Menu console, Quitter et Retour au PC. Le jeu est **mis en pause** tant qu'un menu est ouvert (réglage
  « Mettre le jeu en pause dans les menus »).
- **Compteur FPS** (réglage ou menu Guide) : en haut à droite de la télé, vert / jaune / rouge, mesuré avec PresentMon.
- **Triches** (jeux d'émulateur Switch) :
  - **Recherche de valeur** dans la mémoire de l'émulateur : cherchez une valeur connue, affinez, nommez-la, puis
    modifiez-la (±1, ±10, valeur exacte) ou figez-la. Les triches à pointeurs gardent leurs chemins et la valeur est
    retrouvée automatiquement (`console-cheats.json`). Les noms se modifient à la manette.
  - **Codes de triche** au format Atmosphère : fichiers `.txt` ou recherche en ligne (switch-cheats-db, et
    [CheatSlips](https://www.cheatslips.com) avec un jeton gratuit), installés comme modules complémentaires de
    l'émulateur, désactivés par défaut. L'export vers Atmosphère est possible.
- **Souris** : le curseur se masque en jeu après 2 s sans bouger et revient à la fin du mode console.
- **Manettes** : Xbox, **PlayStation (DualSense et DualShock 4, USB et Bluetooth)** et **Switch Pro / Joy-Con** (USB ou
  Bluetooth ; − = Vue, + = Menu, L / R = LB / RB, Home = bouton Xbox). Chaque manette connectée s'affiche en haut à
  droite avec sa batterie, et une notification discrète apparaît sur le jeu quand une batterie descend à 50 % puis devient faible.

| | |
|---|---|
| ![Thème rouge](docs/console-rouge.jpg)<br><sub>Description d'un jeu et thème à fond animé</sub> | ![Thème or](docs/console-or.jpg)<br><sub>Chaque thème change les couleurs, le fond et l'illustration</sub> |
| ![Jaquettes 3D](docs/console-jaquettes-3d.jpg)<br><sub>Jaquettes 3D</sub> | ![Jaquettes 3D et thèmes](docs/console-jaquettes-3d-themes.jpg)<br><sub>Panneau des thèmes avec aperçu en direct</sub> |

**Manette Xbox**

| Action | Boutons |
|---|---|
| Lancer le mode console depuis le PC | **Vue ⧉ + Menu ≡** (modifiable : LB+RB+Menu, LB+RB+Vue) |
| Volume (menu et jeux) | **Vue ⧉ + RT** / **Vue ⧉ + LT** |
| Naviguer, jouer, retour | Croix ou stick, **A**, **B** |
| Plateformes / thèmes / infos / quitter le jeu | **LB RB** / **Menu ≡** / **Y** / **X** |
| Menu Guide pendant un jeu (pause, triches, FPS…) | Appui court sur le bouton Xbox |
| Retour au menu pendant un jeu | Maintenir le bouton Xbox |

### Télé en réseau (facultatif)

Avec une **Google TV / Android TV** sur le même réseau, OXYN peut **l'allumer** au lancement du mode console, la
basculer sur **l'entrée HDMI du PC**, régler son **vrai volume** et la **mettre en veille** au retour (deux options
distinctes). Dans la partie télévision des réglages : *Rechercher*, *Associer* (un code s'affiche sur la télé), puis
choisissez l'entrée HDMI du PC et *Tester*.

| Télé | Allumer / éteindre | Volume de la télé | Entrée HDMI du PC |
|---|---|---|---|
| Google TV / Android TV (Sony, TCL, Hisense, Philips, Xiaomi…) | Oui (*) | Oui | Oui : *Tester*, sinon *Chercher la méthode* |
| Samsung (Tizen), LG (webOS), Philips non Android | Non | Volume de Windows | Non |
| Télé hors réseau | Non | Volume de Windows | Non |

(*) Pour allumer la télé depuis la veille, activez le réveil par le réseau sur la télé : *Wake on Wireless LAN* (Wi-Fi)
ou *Wake-on-LAN* (câble), parfois *Allumer avec Chromecast*. Chaque marque change d'entrée à sa façon : **Chercher la
méthode** essaie les méthodes connues une à une et garde celle qui affiche l'entrée du PC.

## Plugins et packs d'icônes

- **Plugins** : un plugin est un petit programme (exe, Node.js, Python ou PowerShell) qui dialogue avec OXYN par un
  WebSocket local. Ses actions apparaissent dans la bibliothèque d'actions de la page Switch ; il peut mettre à jour en
  direct le titre, l'image et l'état de ses tuiles. Un plugin doit être approuvé avant de s'exécuter, ses permissions
  étant affichées.
  - **Catalogue** (Paramètres → Plugins) : recherche GitHub (topics `oxyn-plugin`, `streamdeck-plugin`), installation
    en un clic de la dernière release (téléchargements vérifiés par empreinte), et mises à jour. Les plugins « testés
    avec OXYN » (code non relu) sont listés dans [plugins/catalogue.json](plugins/catalogue.json).
  - **Plugins Stream Deck d'Elgato** : les plugins open source (`.streamDeckPlugin` non chiffré, dossier `.sdPlugin`)
    fonctionnent, avec leur inspecteur de propriétés affiché dans l'inspecteur de tuile (WebView2). Node.js est
    téléchargé une fois depuis nodejs.org si le PC n'en a pas. Les plugins de la Marketplace Elgato sont chiffrés et ne
    fonctionnent pas ; les actions à molette (Stream Deck +) non plus.
  - Écrire un plugin : [docs/plugins.md](docs/plugins.md) et l'exemple [plugins/exemple-compteur](plugins/exemple-compteur).
- **Packs d'icônes** : dans le sélecteur d'icône d'une tuile, **Pack d'icônes…** importe un pack d'icônes Stream Deck
  (`.streamDeckIconPack`, icônes SVG comprises), un zip ou un dossier d'images. Chaque pack devient une catégorie
  consultable. Une icône monochrome de pack peut être recolorée.

## Compilation

### Application Windows

Prérequis : SDK .NET 8 et, pour l'installateur, [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
# Développement
dotnet build Oxyn.sln -c Debug

# Build de release, puis installateur (Oxyn\installer\output\OxynSetup.exe)
dotnet publish Oxyn\Oxyn.csproj -c Release -o Oxyn\bin\publish
dotnet build Oxyn.SensorBridge -c Release   # pont de capteurs, repris par l'installateur
.\Oxyn\Tools\MakeBridgeManifest.ps1          # SHA-256 du pont et du script d'installation, vérifiés avant la copie élevée
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" Oxyn\installer\Oxyn.iss
.\Oxyn\Tools\SignRelease.ps1                 # signe OxynSetup.exe, écrit OxynSetup.exe.sig et OXYN.zip
```

La version se définit dans `Oxyn\Oxyn.csproj` (`<Version>`) et doit être reprise dans `Oxyn\installer\Oxyn.iss`
(`MyAppVersion`).

**Publier une release (signature des mises à jour).** OXYN n'installe une mise à jour en silence que si elle porte une
signature ECDSA P-256 valide. La clé privée est dans `Oxyn\Secrets\`, qui n'est pas dans le dépôt (exclu de git) :
sauvegardez-la ailleurs et ne la publiez jamais. Elle est créée une fois par `Oxyn\Tools\NewSigningKey.ps1` ; la clé
publique est dans `UpdateSignature.PublicKey`. `SignRelease.ps1` place `OxynSetup.exe.sig` dans `OXYN.zip`, à côté de
`OxynSetup.exe` (un seul fichier, un seul téléchargement). Publiez `OXYN.zip` comme fichier de la release avec le tag de
version (`V2.12.1`), accompagné de `switchdeck.bin`. Changer la clé impose de diffuser une version à installer à la main.

La clé de la Control API de Voicemod n'est pas non plus dans le dépôt : elle est intégrée à la compilation depuis
`Oxyn\Secrets\voicemod.key`, un fichier non suivi. Sans elle tout se compile, mais l'intégration Voicemod signale une clé
manquante. Les clés sont délivrées par Voicemod. L'identifiant client de l'application Twitch est public et figure dans le code.

### Payload Switch

Prérequis : [devkitPro](https://devkitpro.org/wiki/Getting_Started) avec devkitARM, et git.

```powershell
$env:MSYSTEM = 'MSYS'
& C:\devkitPro\msys2\usr\bin\bash.exe -l payload/build.sh          # sortie : payload/output/switchdeck.bin
& C:\devkitPro\msys2\usr\bin\bash.exe -l payload/build.sh clean
```

Au premier lancement, `build.sh` télécharge le BDK de hekate (version v6.5.4) dans `third_party/hekate`.

Le protocole USB est défini en double et les deux copies doivent rester identiques :
`payload/src/deck_proto.h` (Switch) et `Oxyn/Deck/DeckProtocol.cs` (PC).

## Arborescence du dépôt

```
├── Oxyn/                 Application WPF
│   ├── App.xaml(.cs)        Démarrage : instance unique, erreurs globales, icône de notification
│   ├── WidgetManager*.cs    Registre des modules, création des fenêtres, boucle de rafraîchissement
│   ├── Windows/             Fenêtres : cadre des widgets, Paramètres, dialogues de raccourcis et de tuiles
│   ├── Widgets/             Contenu de chaque module
│   ├── Controls/            Contrôles réutilisables : jauges, courbes, éditeur et inspecteur, disposition libre
│   ├── Deck/                Module Switch : protocole et liaison USB, rendu de l'écran, tuiles, clavier, mode nuit
│   ├── Console/             Interface TV du mode console : intros, jaquettes 3D, menu Guide, FPS, triches
│   ├── Services/            Logique métier et accès système (capteurs, audio, média, électricité, profils, agenda,
│   │                        mises à jour, OBS, Twitch, Voicemod, packs d'icônes, styles en cascade)
│   ├── Plugins/             Plugins : manifestes (OXYN et Stream Deck), hôte WebSocket, Node.js, catalogue GitHub
│   ├── Infrastructure/      Transversal : chemins, journal, fichiers JSON sûrs, instance unique
│   ├── Interop/             Appels Win32/COM (bureau, raccourci global, saisie simulée, sortie audio)
│   ├── Converters/, Models/, Themes/, Assets/
│   ├── Tools/               Installation du pont de capteurs, manifeste du pont, signature des releases, PresentMon (FPS)
│   └── installer/           Script Inno Setup
├── Oxyn.SensorBridge/      Pont de capteurs (.NET Framework 4.7.2, LibreHardwareMonitor + PawnIO)
├── payload/                Payload Switch en C (GPL-2.0)
├── plugins/                Plugin d'exemple et liste « testés avec OXYN » du catalogue
└── docs/                   Images de la documentation, guide des plugins
```

Règles de conception :

- **Un module en panne n'arrête jamais les autres** : chaque lecture est protégée, les erreurs répétées ne sont
  journalisées qu'une fois par session.
- **Aucune perte de données** : les fichiers sont écrits de façon atomique ; un fichier illisible est mis de côté
  (`*.corrupt-date.json`) au lieu d'être écrasé ; un échec de sauvegarde est signalé.
- **Les ressources système sont libérées** : objets COM audio, processus, poignées d'icônes.

## Données

Tout se trouve dans `%AppData%\Oxyn`. OXYN s'appelait **SysDeck** ; les réglages de SysDeck 1.x ne sont plus convertis.
L'installateur remplace l'installation précédente. Le pont de capteurs écrit dans `C:\ProgramData\Oxyn`.

| Fichier / dossier | Contenu |
|---|---|
| `config.json` | Réglages, thème, apparence des modules, positions, Switch, applications connectées. Le mot de passe OBS et les jetons Twitch sont chiffrés (DPAPI, compte Windows courant). |
| `config.avant-refonte.json` | Copie de la configuration faite lors du passage à la 2.9.0 |
| `shortcuts.json` | Entrées de la barre de raccourcis |
| `agenda.json` | Événements et rappels du calendrier |
| `custom-colors.json` | Couleurs personnalisées du sélecteur de couleur |
| `power-usage.json` | Historique de consommation électrique |
| `console-games.json`, `console-state.json` | Jeux du mode console ; état à restaurer après un plantage |
| `console-cheats.json`, `cheat-codes.json` | Valeurs de triche enregistrées ; codes de triche par jeu |
| `Icons/`, `Backgrounds/`, `Fonts/` | Copies des icônes, images de fond et polices importées |
| `IconPacks/` | Packs d'icônes importés (SVG convertis en PNG) |
| `Plugins/`, `logs/plugins/` | Plugins installés et leurs journaux |
| `Runtime/`, `WebView2/` | Node.js téléchargé pour les plugins, profil du moteur de la page de réglages des plugins |
| `logs/oxyn.log` | Journal (1 Mo max, le précédent est gardé sous `oxyn.old.log`) ; `logs/rapports/` contient les rapports d'erreur |

La variable d'environnement `OXYN_DATA_DIR` désigne un autre dossier (profil portable) ; une instance tourne par
dossier de données.

## Dépannage

- **Un module reste vide** : consultez `%AppData%\Oxyn\logs\oxyn.log`.
- **Après un plantage** : un rapport d'erreur peut être copié depuis la fenêtre qui le propose.
- **Pas de température du processeur ni de capteurs de carte mère** : réinstallez OXYN en cochant « Tous les capteurs ».
  L'installation est journalisée dans `C:\ProgramData\Oxyn\install-sensors.log`, le pont lui-même dans
  `C:\ProgramData\Oxyn\sensor-bridge.log`. PawnIO doit figurer dans les applications installées de Windows ; si le pont
  cesse d'écrire, OXYN relance sa tâche.
- **Le bouton Xbox n'ouvre pas le menu Guide** : dans Windows, désactivez « Ouvrir la Xbox Game Bar avec ce bouton de
  la manette » ; Steam Input peut aussi s'emparer du bouton.
- **Codes CheatSlips : « Quota exceeded for today »** : le compte gratuit a une limite quotidienne, réessayez le lendemain.
- **Switch non détectée** : vérifiez que le payload affiche « En attente du PC » et utilisez un câble USB-C de données.
- **Switch refusée ou Joy-Con sans effet** : copiez le `switchdeck.bin` de la release sur la carte SD (protocole v8 requis).
- **La télé ne s'allume pas** : réveil par le réseau non activé sur la télé, ou télé sur un Wi-Fi « invité » isolé du PC.
- **La télé clignote quelques secondes après la bascule** : un écran DisplayPort du PC passe en veille profonde et se
  déconnecte ; désactivez sa veille profonde.
- **Un émulateur se ferme aussitôt** : consultez `%AppData%\Oxyn\logs\oxyn.log`.
- **La barre de recherche n'affiche aucun favori** : aucun n'est ajouté par défaut ; ajoutez-les dans les réglages du
  widget. « Ajouter depuis le navigateur » ne lit que les navigateurs Chromium (Chrome, Edge, Brave, Opera), et
  seulement celui défini par défaut dans Windows ; sinon utilisez « Ajouter à la main ».
- **Barre de recherche : « / » n'affiche rien** : il n'y a aucune commande par défaut ; ajoutez-les dans les réglages du widget.
- **Météo, qualité de l'air ou soleil vides** : renseignez la ville dans les réglages des Widgets, puis « Rechercher ».
- **Application connectée en erreur** : la carte de l'application (Paramètres → Comptes) en donne la raison. Vérifiez
  qu'OBS ou Voicemod est lancé. Pour Twitch, déconnectez-vous puis reconnectez-vous après une mise à jour qui demande de
  nouvelles permissions.

## Licences et crédits

- Application Windows (tout sauf `payload/`) : [MIT](LICENSE).
- Payload Switch (`payload/`) : [GPL-2.0](payload/LICENSE), car il repose sur le BDK de
  [hekate](https://github.com/CTCaer/hekate) (CTCaer, naehrwert).
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0),
  [NAudio](https://github.com/naudio/NAudio) (MIT), [HidSharp](https://www.zer7.com/software/hidsharp) (Apache-2.0).
- [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel, MIT) pour la mesure des FPS.
- Police [Inter](https://github.com/rsms/inter) (SIL Open Font License 1.1) pour les écrans du payload Switch.
- [PawnIO](https://pawnio.eu) (namazso, GPL-2.0), pilote d'accès au matériel, installé tel quel par son installateur officiel.
- Logos de marques : [Simple Icons](https://simpleicons.org) (CC0). Les marques appartiennent à leurs propriétaires.
- [SharpVectors](https://github.com/ElinamLLC/SharpVectors) (BSD-3-Clause) pour les icônes SVG,
  [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) (Microsoft) pour les pages de réglages des plugins,
  [Node.js](https://nodejs.org) (MIT, téléchargé à la demande) pour les plugins JavaScript.
- Données de météo, de qualité de l'air, de lever et coucher du soleil : [Open-Meteo.com](https://open-meteo.com) (CC BY 4.0).
- Image de la Lune : carte couleur LROC du Scientific Visualization Studio de la NASA ([CGI Moon Kit](https://svs.gsfc.nasa.gov/4720)), projetée sur un disque.

Nintendo Switch et Joy-Con sont des marques de Nintendo. Stream Deck et Elgato sont des marques de Corsair. OBS Studio,
Twitch et Voicemod sont des marques de leurs détenteurs respectifs. Ce projet n'est ni affilié à Nintendo, Corsair, OBS,
Twitch ou Voicemod, ni approuvé par eux.
