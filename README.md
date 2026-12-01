# TuneOptimization

**Optimiseur Windows 11 pour le gaming et la connexion, en un seul `.exe`.**
Il analyse ton PC, ne propose que ce qui le concerne, sauvegarde tout avant de toucher à quoi que ce soit, et **annule tout en un clic**.

![Accueil](docs/captures/home.png)

- Un seul fichier, rien à installer (C# / .NET 10, WPF, autonome).
- Fonctionne sur n'importe quel PC Windows 11 : fixe ou portable, Intel ou AMD, carte graphique AMD, NVIDIA ou Intel.
- Uniquement des optimisations dont le gain est **prouvé** ou **documenté**. Les tweaks placebo sont listés… et pas implémentés.
- Compatible anti-cheats (FACEIT, Vanguard, EAC, BattlEye…) : jamais de modification de leurs services, de VBS, de TPM ni de Secure Boot.
- Mesures avant/après (RAM, processus, ping, jitter, perte de paquets, serveurs Valve, FPS avec PresentMon). Si une optimisation n'apporte rien, l'appli le dit.

---

## Télécharger et lancer

1. Va dans **Releases** (à droite sur la page GitHub) et télécharge `TuneOptimization.exe`.
2. Double-clique dessus et accepte la demande d'administrateur : il en a besoin pour modifier Windows.
3. Si Windows affiche « Windows a protégé votre ordinateur » (SmartScreen), clique sur **Informations complémentaires → Exécuter quand même**. Ça arrive avec tout `.exe` qui n'est pas signé par un certificat payant.

Aucun binaire n'est téléchargé pendant l'exécution. Les seules connexions sont celles des tests réseau, et elles sont visibles :
- liste des relais Valve (API publique Steam) ;
- fichiers de données de test Cloudflare pour le bufferbloat ;
- requêtes DNS ;
- réinstallation d'applis depuis le Microsoft Store si tu annules leur suppression.

## Utilisation en 4 étapes

1. **Accueil** : TuneOptimization détecte ton matériel et calcule un score « état actuel ». Il vérifie aussi ce qu'il ne peut pas régler à ta place (XMP/EXPO, fréquence de l'écran, câble branché sur la bonne carte, ReBAR, pilote, BIOS, prérequis anti-cheat) et explique quoi faire.
2. **Mesures** : clique sur **Mesurer « avant »**. Pour les FPS, ajoute une capture PresentMon en jeu (optionnel).
3. **Optimisations** : choisis un profil, ajuste les cases, regarde l'**Aperçu des changements**, puis clique sur **Appliquer**.
   - **Sûr** : rien qui puisse casser quoi que ce soit.
   - **Gaming** (recommandé) : tout ce qui a un gain prouvé.
   - **Agressif** : ajoute les gains marginaux.
   - **Perso** : tu coches toi-même. Les options ⚠️ ne sont jamais cochées automatiquement.
4. Redémarre, puis **Mesurer « après »** : l'écran de comparaison dit franchement ce qui a changé et ce qui n'a rien changé.

![Optimisations](docs/captures/tweaks.png)

## Ce que fait TuneOptimization

Le détail complet (≈ 100 lignes avec gain, risque et source) est dans [docs/RECHERCHE-OPTIMISATIONS.md](docs/RECHERCHE-OPTIMISATIONS.md).

| Catégorie | Exemples | Gain |
|---|---|---|
| Gaming | Plan d'alimentation adapté au PC (Ultimate sur fixe, « Meilleures performances » sur portable, Utilisation normale sur Ryzen X3D 2 CCD), Mode Jeu, Game DVR coupé, optimisations des jeux fenêtrés, HAGS si la carte le gère, jeux forcés sur le GPU dédié, accélération souris, touches rémanentes | ✅ / 🟡 |
| Programmes au démarrage | Liste à cocher avec recommandations ; les enregistreurs vidéo en continu (Medal, Overwolf…) sont signalés | ✅ |
| Réseau | P2P des mises à jour coupé, économies d'énergie de la carte (EEE, Green Ethernet, PCIe K1…) selon le modèle détecté, Wi-Fi réglé pour la latence, autotuning TCP vérifié, test DNS, ping/jitter/perte vers les serveurs Valve, bufferbloat, bouton « Réparer le réseau » | ✅ / 🟡 |
| Services | Télémétrie, cartes, démo commerciale, Fax… en **Manuel** plutôt que Désactivé. Bluetooth, Xbox et spouleur seulement si le matériel est absent ou si tu confirmes | 🟡 |
| Applis préinstallées | Clipchamp, Actualités, Météo, Solitaire, Teams perso, Copilot, Widgets… dans une liste à cocher | 🟡 / ✅ |
| Télémétrie, pubs, IA | Installations silencieuses d'applis promues, suggestions, recherche Bing, ID publicitaire, Copilot, Recall (Copilot+ PC), Widgets, Edge en fond | ✅ |
| Réparer les anciens tweaks | Services utiles désactivés par Hone/Atlas/WinUtil/scripts, options de démarrage tweakées (HPET, hyperviseur coupé), fichier d'échange désactivé, clés placebo | ✅ |
| Nettoyage | Temporaires, composants Windows Update (DISM), cache P2P, Assistant de stockage, TRIM | ✅ |
| Windows Update | Pause 1 à 5 semaines (option), pilotes exclus de Windows Update, pas de redémarrage auto en session. **Jamais coupé** | ✅ / 🟡 |

### Ce que TuneOptimization ne touche jamais

- **Sécurité** : Defender, pare-feu, UAC, SmartScreen, TPM, Secure Boot, mitigations Spectre/Meltdown.
- **Anti-cheats** : FACEIT, Vanguard, EAC, BattlEye…
- **Système** : services audio, réseau de base et Microsoft Store, pilotes graphiques et leurs services, BIOS.
- **VBS / Intégrité mémoire** : option avancée ⚠️ **verrouillée** si FACEIT ou Vanguard est installé (ils peuvent l'exiger).

### Ce qui est volontairement écarté (placebo ou dangereux)

Nagle/TcpAckFrequency (CS2 passe en UDP), NetworkThrottlingIndex, SystemResponsiveness, timer resolution / HPET / `disabledynamictick`, Win32PrioritySeparation, priorités MMCSS, couper IPv6, SysMain ou l'indexation, vider Prefetch, « nettoyeurs de RAM », mode MSI forcé, C-states… La raison et la source de chaque refus sont dans le document de recherche.

## Tout annuler

- Onglet **Annuler et journal** → **Tout annuler** : chaque élément revient à l'état sauvegardé juste avant sa modification, de la plus récente à la plus ancienne (services, registre, tâches planifiées, réseau, DNS, plan d'alimentation, options de démarrage). Les applis supprimées sont réinstallées depuis le Microsoft Store.
- **Annulation par catégorie** sur la même page.
- **Point de restauration système** créé avant chaque application. En dernier recours : `Win+R` → `rstrui`.
- **Sauvegardes JSON** dans `C:\ProgramData\TuneOptimization\Sauvegardes` : une par séance, avec l'état d'origine exact de chaque élément.
- **Journal détaillé** dans `C:\ProgramData\TuneOptimization\Journaux`.
- L'appli s'appelait **ClutchTune** en v1.0.0. Ses sauvegardes (`C:\ProgramData\ClutchTune`) sont reprises automatiquement au premier lancement : « Tout annuler » les retrouve.

Seul le nettoyage (fichiers temporaires, corbeille, caches, DISM) est non réversible par nature. Il est signalé avant d'appliquer.

## Mesures

- **Système au repos** : RAM utilisée (moyenne sur 10 s), processus, services en cours, programmes au démarrage.
- **Réseau** : ping, jitter et perte (100 paquets) vers ta box, Cloudflare, Google, Quad9 et les relais Valve en Europe (liste lue en direct sur l'API publique Steam). Un relais qui ne répond pas est marqué « non mesurable », jamais inventé.
- **FPS (optionnel)** : [PresentMon](https://github.com/GameTechDev/PresentMon/releases), l'outil open source d'Intel. TuneOptimization ne le télécharge pas : tu indiques le `.exe`, il lance la capture sur `cs2.exe` (ou un autre jeu) et calcule les FPS moyens, le 1 % low et le 0,1 % low (FPS moyens des 1 % / 0,1 % d'images les plus lentes).
- **Verdict honnête** : un écart plus petit que le bruit de mesure s'affiche « Aucun effet mesurable ».

## Compiler soi-même

Prérequis : Windows 10/11 et le [SDK .NET 10](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`).

```powershell
.\build.ps1                 # crée dist\TuneOptimization.exe
.\build.ps1 -Detect         # + analyse en lecture seule de ton PC (aucune modification)
.\build.ps1 -Sandbox        # + autotest complet dans Windows Sandbox
```

## Tests

- **Autotest intégré** (`TuneOptimization.exe --selftest <dossier>`), à lancer uniquement dans une machine jetable. Il :
  - applique un maximum d'optimisations ;
  - annule **tout** ;
  - vérifie que chaque élément est revenu **exactement** à son état d'origine ;
  - teste les mesures, et fait tourner des tests unitaires (références de RAM, familles de GPU, analyse PresentMon, paquets DNS).
- **GitHub Actions** fait tourner cet autotest à chaque version, dans une VM Windows Server 2025 (même base que Windows 11 24H2). Le rapport est joint à chaque release.
- **Windows Sandbox** : `.\build.ps1 -Sandbox`. Il faut la virtualisation activée dans le BIOS (VT-x / SVM).
- **Analyse sans risque** : `TuneOptimization.exe --detect <dossier>` écrit un rapport de ce qui serait proposé, sans rien modifier.

## Publier une version

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Le workflow compile, lance l'autotest et crée la release avec `TuneOptimization.exe` et le rapport d'autotest.

## FAQ

**Est-ce que ça peut me faire bannir ?**
Non. TuneOptimization ne touche ni aux jeux, ni à leurs fichiers, ni aux anti-cheats. Les réglages Windows qu'un anti-cheat peut exiger (TPM, Secure Boot, VBS) sont protégés.

**Pourquoi mon score ne monte pas à 100 ?**
Une partie du score dépend de réglages que seul toi peux faire : BIOS (XMP, ReBAR), câble, écran, pilote. L'accueil t'explique lesquels.

**Mon antivirus râle.**
Les optimiseurs modifient le registre et les services, ce qui peut déclencher des alertes heuristiques. Le code est entièrement lisible dans ce dépôt et l'exe est compilé par GitHub Actions à partir de ce code.
