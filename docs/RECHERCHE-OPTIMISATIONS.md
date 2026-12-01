# ClutchTune : recherche des optimisations (étape 1)

> Date : 2026-12-01. Cible : **n'importe quel PC sous Windows 11** (23H2 → 25H2 et plus), fixe ou portable, CPU Intel/AMD, GPU AMD/NVIDIA/Intel.
> Le programme **analyse la machine** et ne propose que ce qui la concerne. Le PC de Thomas sert de cas test (section 14).
> « ClutchTune » est un nom provisoire.

## Légende

| Badge | Sens | Dans le programme |
|---|---|---|
| ✅ | Gain prouvé : mesuré par des tests sérieux, ou mécanisme documenté par Microsoft ou le constructeur | coché dans les profils indiqués |
| 🟡 | Gain marginal ou situationnel | coché seulement dans certains profils |
| ❌ | Placebo, obsolète ou dangereux | **pas implémenté** (section 11) |
| ⚠️ | Risqué (sécurité ou stabilité) | **décoché par défaut**, avertissement, jamais dans un profil |
| 🔍 | Diagnostic / conseil : le programme vérifie et explique, il ne touche pas au BIOS ni aux pilotes | affiché sur l'accueil |

**Profils** : **S** = Sûr · **G** = Gaming (recommandé) · **A** = Agressif · **Perso** = seulement si tu coches toi-même.

**Vérité qui dérange** : les gros gains viennent rarement de Windows. Ils viennent de la RAM (XMP), de l'écran réglé à la bonne fréquence, d'un câble Ethernet, d'un pilote à jour et de l'absence d'enregistreur vidéo en arrière-plan. La plupart des tweaks registre « magiques » sont du placebo. Le programme le dit, et il mesure avant/après.

---

## 0. Moteur d'analyse (ce qui rend le programme utilisable sur n'importe quel PC)

| Détection | Comment (API Windows, aucun outil tiers) | Effet sur les propositions |
|---|---|---|
| Version et édition de Windows | Registre `CurrentVersion` (DisplayVersion, CurrentBuild, EditionID) | Chaque tweak déclare build min/max et éditions. Absent sur la build → ignoré proprement + ligne dans le log. Windows 10 → analyse seule, aucune modif. Édition Home → pas de stratégies réservées à Pro. |
| Langue de Windows | — | Seulement des identifiants neutres (noms de services, `RegistryKeyword` des cartes réseau, GUID powercfg), jamais les noms affichés, qui changent selon la langue. |
| Fixe ou portable | `Win32_SystemEnclosure.ChassisTypes` + `Win32_Battery` | Portable : pas de plan Performances optimales sur batterie, hibernation gardée, réglages Wi-Fi, GPU dédié forcé pour les jeux. |
| Modern Standby | `powercfg /a` (S0 Low Power Idle) | Plan Performances optimales bloqué → mode « Meilleures performances » sur Utilisation normale. |
| CPU | `Win32_Processor` + `GetLogicalProcessorInformationEx` | Intel hybride (P/E-cores). **Ryzen X3D bi-CCD** (7900X3D, 7950X3D, 9900X3D, 9950X3D…) → plan Utilisation normale + Mode Jeu + Game Bar **obligatoires** (parking des cœurs AMD). |
| GPU | DXGI + `Win32_VideoController` + registre du pilote | Marque, génération (Polaris / RDNA / RTX / Arc…), version et date du pilote, multi-GPU (iGPU + dGPU), support HAGS (`D3DKMTQueryAdapterInfo`), ReBAR (fenêtre mémoire PCI du GPU > 256 Mo). |
| Écrans | `QueryDisplayConfig` / `EnumDisplaySettings` | Fréquence actuelle vs max, GPU auquel l'écran est branché. |
| RAM | `Win32_PhysicalMemory` | Quantité, canaux, fréquence réglée vs fréquence lue dans la référence du kit (heuristique XMP/EXPO, niveau de confiance affiché). |
| Stockage | `MSFT_PhysicalDisk` + `fsutil` | SSD/HDD/NVMe, TRIM, jeux sur HDD (bibliothèques Steam, Epic, Battle.net, EA, Ubisoft lues dans leurs fichiers de config). |
| Réseau | `MSFT_NetAdapter` + `MSFT_NetAdapterAdvancedProperty` | Ethernet ou Wi-Fi actif, vitesse du lien, fabricant (Intel, Realtek, Killer, Marvell, MediaTek, Qualcomm). Un réglage avancé n'est touché que s'il existe sur la carte. |
| Périphériques | Classes PnP | Bluetooth, imprimante physique (≠ PDF/XPS/OneNote), lecteur d'empreinte, carte à puce, manette Xbox, tactile/stylet. Les services liés ne sont touchés que si le matériel est absent. |
| Anti-cheats | Services et pilotes : FACEIT, vgc/vgk (Vanguard), EasyAntiCheat*, BEService, EAAntiCheat, ESEA, Ricochet… | Jamais touchés. VBS/HVCI **verrouillés** si FACEIT ou Vanguard est présent. |
| Virtualisation | Hyper-V, WSL, Sandbox, VirtualBox, VMware, Docker | Services Hyper-V jamais touchés, VBS verrouillé. |
| Applis | Appx + clés Uninstall + Run/StartupApproved | Xbox/Game Pass installé → services Xbox gardés sauf confirmation. Enregistreurs en arrière-plan signalés. Anciens optimiseurs détectés (Hone, Atlas, WinUtil, scripts). |
| Anciens tweaks | Registre, `bcdedit`, services, plans d'alimentation | Section 10 « Réparer ». |

---

## 1. Diagnostics matériel et conseils (🔍 : le programme explique, il ne modifie rien)

| ID | Vérification | Pourquoi / gain réel | Proposé si… | Classe | Src |
|---|---|---|---|---|---|
| D1 | **XMP / EXPO désactivé** | La RAM tourne à sa vitesse de secours (DDR4 2133–2666, DDR5 4800) alors que le kit est vendu plus rapide. CS2 profite directement de la bande passante mémoire, surtout sur les **1 % low** en 1080p (quand le CPU limite). Conseil BIOS selon la marque de carte mère (ASUS : Ai Overclock Tuner → XMP I · MSI : A-XMP · Gigabyte : XMP/EXPO · ASRock : DRAM Profile). | Vitesse réglée < vitesse lue dans la référence | ✅ | S14 |
| D2 | RAM en single channel | Une seule barrette, ou deux sur le même canal → bande passante divisée par 2 | `DeviceLocator` | ✅ | S14 |
| D3 | Écran pas à sa fréquence max | Ex. écran 144 Hz réglé à 60 Hz : le gain le plus visible qui existe | Fréquence actuelle < max | ✅ | — |
| D4 | Écran branché sur la carte mère | Le jeu passe par l'iGPU ou par une recopie d'image | Écran principal sur l'iGPU alors qu'un GPU dédié existe | ✅ | — |
| D5 | ReBAR / SAM | **Intel Arc : indispensable** (jusqu'à −24 % sans, avec saccades). AMD RX 6000+ / NVIDIA RTX 30+ : de 0 à quelques % selon le jeu. GPU non compatible (Polaris, GTX…) → « non supporté, rien à faire ». Conseil BIOS : Above 4G Decoding ON + Re-Size BAR ON + CSM OFF. | GPU compatible et fenêtre ≤ 256 Mo | ✅ Arc · 🟡 autres | S22 |
| D6 | Pilote GPU ancien | Date du pilote > 3 mois → lien vers la page officielle. Cas spécial : Polaris/Vega sont sur la branche AMD « legacy » (26.5.2, mai 2026), sans nouvelles optimisations. | Toujours | ✅ | S11 |
| D7 | Réglages pilote recommandés (affichés, pas appliqués) | AMD : Anti-Lag (Polaris → Anti-Lag v1 dans Adrenalin ; RDNA et plus → Anti-Lag 2 directement dans les options de CS2), Instant Replay OFF, Chill/Boost OFF en compétitif, FreeSync ON. NVIDIA : Reflex en jeu, Instant Replay OFF. | Selon marque et génération | ✅ | S12 |
| D8 | BIOS ancien | Date > 2 ans → conseil de mise à jour (sécurité, stabilité, compatibilité CPU) | Toujours | 🟡 | — |
| D9 | Jeux installés sur un HDD | Saccades de chargement et de streaming des textures | Bibliothèque sur HDD | ✅ | — |
| D10 | Disque système plein (< 15 % libre) | Mises à jour et caches de shaders ralentis | Seuil | 🟡 | — |
| D11 | Lien Ethernet < 1 Gbit/s ou half duplex | Câble ou port abîmé | Vitesse négociée basse | ✅ | — |
| D12 | Wi-Fi au lieu d'Ethernet | Jitter et pertes → conseil câble ou CPL | Wi-Fi actif | ✅ | — |
| D13 | Bufferbloat | Le ping explose quand quelqu'un télécharge. Le vrai remède est la QoS/SQM de la box ou du routeur : le programme l'explique. | Ping au repos vs pendant un téléchargement de test | ✅ | — |
| D14 | Prérequis anti-cheat | TPM 2.0, Secure Boot, VBS, IOMMU affichés en vert/rouge. FACEIT : TPM + Secure Boot obligatoires depuis le 25/11/2025, Windows 11 obligatoire depuis le 14/10/2026, VBS + IOMMU déployés par vagues (Elo élevé d'abord). | FACEIT ou Vanguard détecté | ✅ | S1, S2, S3 |
| D15 | Plan d'alimentation tiers / ancien optimiseur | Info + renvoi vers la section 10 | Détecté | 🔍 | — |

---

## 2. Gaming (Windows)

| ID | Optimisation | Ce que ça fait → gain réel | Risque · Réversible | Proposé si… | Profils | Classe | Src |
|---|---|---|---|---|---|---|---|
| G1 | Plan d'alimentation adapté | Fixe : Performances optimales. Portable sur secteur / Modern Standby : « Meilleures performances ». **Ryzen X3D bi-CCD : Utilisation normale.** Fréquences stables, cœurs qui ne s'endorment pas → surtout les 1 % low. | Conso au repos plus haute · Oui (plan d'origine restauré) | Toujours, selon les règles | G A | 🟡 | S23, S24 |
| G1b | Dans le plan : USB Selective Suspend OFF, PCIe ASPM OFF | Évite micro-coupures et réveils lents de la souris et de la carte réseau | Conso · Oui | PC fixe | G A | 🟡 | — |
| G2 | Mode Jeu ON (vérif) | Priorise le jeu, bloque l'installation de pilotes par Windows Update et les notifications de redémarrage pendant le jeu | Aucun · Oui | S'il est désactivé | S G A | ✅ | Microsoft |
| G3 | Enregistrement en arrière-plan (Game DVR) + captures OFF | Windows dit lui-même que l'option « peut affecter les performances ». La Game Bar reste installée. | Plus de clip auto Windows · Oui | S'il est actif | S G A | ✅ | Microsoft |
| G4 | Optimisations pour les jeux fenêtrés ON | Passe les jeux DX10/DX11 en fenêtré/sans bordure au « flip model » → moins de latence | Déchirure possible dans de rares jeux · Oui | Si OFF | S G A | ✅ | S9 |
| G5 | HAGS (planification GPU accélérée) | ON si la carte le supporte (obligatoire pour la génération d'images DLSS), neutre sinon. Pas supporté → ignoré. | Rare instabilité · Oui | Support détecté | G A | 🟡 | S13, S25 |
| G6 | GPU haute performance pour chaque jeu | Force le GPU dédié (portables, PC avec iGPU actif) | Aucun · Oui | 2 GPU ou plus | S G A | ✅ | — |
| G7 | Accélération souris OFF | Cohérence au bureau. CS2 utilise l'entrée brute → **aucun effet en jeu**. | Aucun · Oui | Si ON | S G A | 🟡 | — |
| G8 | Raccourcis touches rémanentes / filtres OFF | Plus de pop-up qui te sort du jeu en spammant Shift | Aucun · Oui | Si ON | S G A | ✅ | — |
| G9 | Ne pas déranger automatique en jeu | Confort | Aucun · Oui | Toujours | S G A | 🟡 | — |
| G10 | **Applis au démarrage** (liste à cocher avec recommandations) | Moins de RAM et de CPU au repos, surtout overlays et enregistreurs | Appli à relancer à la main · Oui | Toujours (liste) | G A | ✅ | — |
| G11 | **Enregistreurs en arrière-plan** détectés (Medal, Overwolf/Outplayed, AMD/NVIDIA Instant Replay, enregistrement de fond Steam) | Encodage vidéo permanent = charge GPU/CPU. Conseil + retrait du démarrage auto. | Plus de clip auto · Oui | Détecté | G A | ✅ | — |
| G12 | Effets visuels réduits (transparence, animations) | Bureau seulement, 0 FPS en plein écran | Cosmétique · Oui | Toujours | A | 🟡 | — |
| G13 | Applis en arrière-plan (stratégie globale) | Un peu de RAM | Casse les notifs de certaines applis (Phone Link, Teams) · Oui | Toujours | A | 🟡 | — |
| G14 | Power Throttling OFF | Windows ne bride plus un jeu passé en arrière-plan | Conso · Oui | PC fixe | A | 🟡 | — |
| G15 | Démarrage rapide OFF | Vrai redémarrage → moins de bugs de pilotes | Démarrage un peu plus lent · Oui | Si ON | G A | 🟡 | — |
| G16 | Hibernation OFF | Libère sur C: l'équivalent de la taille de la RAM | Plus d'hibernation · Oui | Fixe (jamais par défaut sur portable) | A | 🟡 | — |
| G17 | Optimisations plein écran (FSO) OFF par jeu | Résultats variables selon les jeux | — · Oui | Par jeu | Perso | 🟡 | — |
| G18 | VRR Windows pour les jeux sans VRR natif | Utile seulement avec un écran FreeSync/G-Sync | — · Oui | — | Perso | 🟡 | — |

---

## 3. Services (Manuel plutôt que Désactivé)

> Honnête : sur Windows 11, la plupart de ces services sont déjà en « Manuel (déclencheur) » et ne tournent pas. Gain FPS ≈ 0. Le vrai gain : quelques processus et Mo en moins, plus de confidentialité. La mesure avant/après le montrera.

| ID | Services | Nouvel état | Proposé si… | Profils | Classe |
|---|---|---|---|---|---|
| SV1 | DiagTrack (télémétrie) | Désactivé (sinon il redémarre) | Toujours | S G A | 🟡 perf · ✅ vie privée |
| SV2 | dmwappushservice | Manuel | Toujours | G A | 🟡 |
| SV3 | MapsBroker (cartes) | Manuel (Désactivé si l'appli Cartes est supprimée) | Toujours | S G A | 🟡 |
| SV4 | RetailDemo, Fax, wisvc (Insider) | Désactivé | Présent / pas Insider | S G A | 🟡 |
| SV5 | WpcMonSvc (contrôle parental) | Manuel | Aucun compte enfant | G A | 🟡 |
| SV6 | lfsvc (géolocalisation) | Manuel | Toujours | A | 🟡 (casse le fuseau horaire auto) |
| SV7 | Spooler (impression) | Désactivé | Aucune imprimante physique | Perso | ⚠️ casse « Imprimer en PDF » |
| SV8 | Bluetooth (bthserv, BTAGService, BthAvctpSvc, BluetoothUserService) | Manuel | Aucune radio BT, ou case « je n'utilise pas le Bluetooth » | G A (si absent) | 🟡 |
| SV9 | Xbox (XblAuthManager, XblGameSave, XboxNetApiSvc) | Manuel | Seulement après confirmation « ni Game Pass ni appli Xbox ». XboxGipSvc gardé si une manette Xbox est vue. Jamais sur Ryzen X3D bi-CCD. | G (avec confirmation) | 🟡 |
| SV10 | Carte à puce (SCardSvr, ScDeviceEnum, SCPolicySvc), biométrie (WbioSrvc) | Manuel | Matériel absent | A | 🟡 |
| SV11 | RemoteRegistry | Désactivé (vérif) | Toujours | S G A | ✅ sécurité |
| SV12 | PhoneSvc, SEMgrSvc | Manuel (vérif du défaut) | Toujours | A | 🟡 |
| SV13 | Killer Network Service / Killer Analytics | Manuel | Carte Killer détectée | A | 🟡 (retours utilisateurs, à vérifier) |

**Jamais touchés** : Windows Update (wuauserv, UsoSvc, BITS, DoSvc), Defender, pare-feu (mpssvc, BFE), audio, services AMD/NVIDIA/Intel, réseau de base (Dhcp, Dnscache, NlaSvc, netprofm, WlanSvc…), Store (ClipSVC, AppXSvc, InstallService), anti-cheats, Hyper-V, TextInputManagementService, SysMain et WSearch (voir section 11).

---

## 4. Bloatware (liste à cocher)

| Appli | Paquet | Cochée en G ? | Remarque |
|---|---|---|---|
| Clipchamp | Clipchamp.Clipchamp | ✅ | |
| Actualités / Météo | Microsoft.BingNews / Microsoft.BingWeather | ✅ | |
| Solitaire | Microsoft.MicrosoftSolitaireCollection | ✅ | |
| Teams (perso) | MSTeams / MicrosoftTeams | ✅ | Tourne au démarrage |
| Copilot / Microsoft 365 Copilot | Microsoft.Copilot / Microsoft.MicrosoftOfficeHub | ✅ | |
| Conseils / Obtenir de l'aide / Hub de commentaires | Microsoft.Getstarted / Microsoft.GetHelp / Microsoft.WindowsFeedbackHub | ✅ | |
| Cartes, Power Automate, To Do, Bing Search, LinkedIn | Microsoft.WindowsMaps, Microsoft.PowerAutomateDesktop, Microsoft.Todos, Microsoft.BingSearch, LinkedIn | ✅ | |
| Dev Home | Microsoft.Windows.DevHome | ✅ | Abandonné par Microsoft |
| Widgets | MicrosoftWindows.Client.WebExperience | ✅ | Ou simple stratégie OFF (T9) |
| Spotify, Phone Link, Lecteur multimédia, Films & TV, Pense-bêtes, Enregistreur vocal, Alarmes, Assistance rapide, nouvel Outlook | divers | ❌ décochées | Tu peux t'en servir |
| Xbox + Game Bar | Microsoft.GamingApp / Microsoft.XboxGamingOverlay | ❌ décochées | Seulement après confirmation Xbox. Jamais sur Ryzen X3D bi-CCD. |
| OneDrive | Win32 | ❌ décoché | Tes fichiers restent sur le PC |

**Jamais proposés** : Store, Edge/WebView2, Photos, Calculatrice, Paint, Bloc-notes, Terminal, App Installer (winget), Xbox Identity Provider (des jeux Steam en ont besoin), extensions de codecs (HEVC, VP9, WebP…).

- **Gain** : 🟡 en général (disque, quelques processus) ; ✅ pour Widgets, Teams et Copilot, qui se lancent au démarrage.
- **Réversible** : 🟡 par réinstallation depuis le Microsoft Store. L'ID Store est sauvegardé et « Annuler » relance l'installation.
- ⚠️ Option Perso : « Supprimer aussi pour les futurs comptes » (paquets provisionnés). Plus dur à annuler.

---

## 5. Télémétrie, pubs, IA

| ID | Optimisation | Ce que ça fait → gain réel | Proposé si… | Profils | Classe | Src |
|---|---|---|---|---|---|---|
| T1 | Télémétrie au minimum autorisé par l'édition | « Requis » sur Home/Pro (0 = Sécurité seulement en Enterprise/Education) | Toujours | S G A | 🟡 perf · ✅ vie privée | — |
| T2 | Tâches planifiées de télémétrie | Compatibility Appraiser (pics CPU signalés par beaucoup d'utilisateurs), ProgramDataUpdater, Consolidator, UsbCeip, DmClient, DmClientOnScenarioDownload, QueueReporting, MareBackup, Autochk\Proxy, DiskDiagnosticDataCollector → désactivées **si elles existent sur la build** | Présentes | S G A | 🟡 | — |
| T3 | ID publicitaire OFF | Vie privée | Toujours | S G A | ✅ | — |
| T4 | Pubs et suggestions | Stoppe l'**installation silencieuse d'applis promues** et les suggestions (Démarrer, Paramètres, écran de verrouillage, « Terminer la configuration », pubs OneDrive dans l'Explorateur) | Toujours | S G A | ✅ | — |
| T5 | Historique d'activité OFF | Vie privée | Toujours | S G A | ✅ | — |
| T6 | Recherche Bing/web dans Démarrer OFF | Recherche locale plus rapide, moins de réseau | Toujours | S G A | ✅ | — |
| T7 | Copilot | Appli désinstallée (si cochée en section 4) + bouton masqué + stratégie | Présent | G A | ✅ vie privée · 🟡 RAM | — |
| T8 | Recall + Click to Do OFF | `AllowRecallEnablement=0`, `DisableAIDataAnalysis=1`. Copilot+ PC seulement (24H2+). Ailleurs → « absent, ignoré ». | Copilot+ PC | S G A | ✅ | S27 |
| T9 | Widgets OFF (stratégie) | RAM au repos | Toujours | S G A | ✅ | — |
| T10 | Fréquence des demandes d'avis = jamais | Moins de pop-ups | Toujours | S G A | 🟡 | — |
| T11 | Edge : Startup Boost + arrière-plan OFF | Edge ne tourne plus quand il est fermé → RAM au repos. Edge reste installé. | Edge pas navigateur par défaut | G A | ✅ | — |
| T12 | Localisation OFF | Vie privée (casse le fuseau horaire auto et la météo) | Toujours | A | 🟡 | — |
| T13 | Rapport d'erreurs Windows OFF | Vie privée | Toujours | A | 🟡 | — |

---

## 6. Réseau

| ID | Optimisation | Ce que ça fait → gain réel | Risque · Réversible | Proposé si… | Profils | Classe | Src |
|---|---|---|---|---|---|---|---|
| N1 | **Optimisation de distribution : P2P OFF** (`DODownloadMode=0`) | Ton PC n'envoie plus de morceaux de mises à jour à d'autres PC → ton upload n'est plus grignoté pendant les parties. Le service reste actif. | Aucun · Oui | Toujours | S G A | ✅ | S19, S4 |
| N2 | Économie d'énergie de la carte OFF (« autoriser l'ordinateur à éteindre ce périphérique ») | Évite micro-coupures et réveils lents | Conso · Oui | Fixe | S G A | ✅ | — |
| N3 | **Énergie Ethernet OFF** : EEE, Green Ethernet, Advanced EEE, Gigabit Lite, Auto Disable Gigabit, Power Saving Mode, Ultra Low Power, System Idle Power Saver, PCIe Link Power Saving, Reduce Speed On Power Down | Évite coupures et pics de latence quand le lien se réveille (cas connu sur Intel I225/I226). Seulement les options présentes sur la carte. | Conso · Oui | Option présente | G A | ✅ | — |
| N4 | Wake-on-LAN OFF | Plus de réveils intempestifs | Plus de réveil à distance · Oui | Toujours | A | 🟡 | — |
| N5 | Modération des interruptions OFF/minimale | Quelques µs de latence en moins, un peu plus de CPU | CPU · Oui | Option présente | A | 🟡 | — |
| N6 | Contrôle de flux OFF | Rarement utile à la maison | — · Oui | Option présente | A | 🟡 | — |
| N7 | Tampons réception/émission augmentés | Moins de pertes en rafale | Un peu de RAM · Oui | Option présente | A | 🟡 | — |
| N8 | Wi-Fi : économie d'énergie OFF, itinérance au minimum, MIMO power save OFF, bande 5/6 GHz préférée | Moins de jitter en Wi-Fi | Conso · Oui | Wi-Fi actif | G A | ✅ | — |
| N9 | Wi-Fi : scan en arrière-plan coupé | Supprime les pics de ping toutes les ~60 s, mais **casse la reconnexion auto** | ⚠️ · Oui (bouton visible) | Wi-Fi actif | Perso | ⚠️ | — |
| N10 | **DNS le plus rapide** (test Cloudflare, Quad9, Google, FAI/box) + option DNS chiffré (DoH natif) | Pages et connexion aux launchers plus rapides. **Ne change PAS le ping en jeu** (c'est dit clairement). | Aucun · Oui (ancien DNS / DHCP restauré) | Gain > 10 ms vs DNS actuel | G A | 🟡 | — |
| N11 | Autotuning TCP = normal, RSS ON (vérif + réparation) | Débit correct | Aucun · Oui | Si cassé | S G A | ✅ | — |
| N12 | QoS DSCP 46 pour les jeux (stratégie QoS Windows) | Utile seulement si ton routeur respecte le DSCP (rare sur les box) | — · Oui | — | Perso | 🟡 | — |
| N13 | Bouton « Réparer le réseau » | Vide le cache DNS, reset winsock + IP, renouvelle le DHCP (redémarrage requis) | — | Outil | — | ✅ quand ça bug | — |
| N14 | Préférer IPv4 à IPv6 (`DisabledComponents=0x20`, la méthode Microsoft) | Seulement si l'IPv6 de la box est défaillant (testé). Couper IPv6 complètement = ❌. | — · Oui | Test IPv6 KO | Perso | 🟡 | S28 |

---

## 7. Nettoyage

| ID | Optimisation | Gain | Proposé si… | Profils | Classe |
|---|---|---|---|---|---|
| C1 | Fichiers temporaires (%TEMP%, Windows\Temp, fichiers de plus de 24 h) | Espace disque, 0 FPS | Toujours | S G A | ✅ |
| C2 | Nettoyage des composants Windows Update (`DISM /StartComponentCleanup`, sans `/ResetBase`) | Espace disque | Toujours | G A | ✅ |
| C3 | Cache de l'optimisation de distribution | Espace disque | Toujours | S G A | ✅ |
| C4 | Assistant de stockage ON (temp auto, ne touche pas aux Téléchargements) | Entretien automatique | Si OFF | S G A | ✅ |
| C5 | TRIM actif + optimisation planifiée des SSD (vérif/réparation) | Perf SSD dans le temps | Si désactivé | S G A | ✅ |
| C6 | Corbeille, Windows.old, `/ResetBase` | Espace, mais **irréversible** | — | Perso + confirmation | ⚠️ |
| C7 | Caches de shaders (DirectX/AMD/NVIDIA) | Seulement pour « réparer » après une mise à jour de pilote foireuse. Sinon saccades le temps de les reconstruire. | — | Perso | ⚠️ |

---

## 8. Windows Update (jamais coupé)

| ID | Optimisation | Ce que ça fait | Proposé si… | Profils | Classe | Src |
|---|---|---|---|---|---|---|
| U1 | Pause 1 à 5 semaines (bouton) | Évite une mise à jour en pleine semaine de tournoi | — | Perso | 🟡 | — |
| U2 | Ne pas inclure les pilotes dans Windows Update (`ExcludeWUDriversInQualityUpdate`) | Empêche Windows Update d'écraser ton pilote AMD/NVIDIA par un vieux. Revers : chipset et autres pilotes à mettre à jour toi-même. Pro et plus (pas d'effet sur Home d'après des retours). | Fixe + GPU dédié (jamais par défaut sur portable) | G A | ✅ | S26 |
| U3 | Heures d'activité larges + pas de redémarrage auto si session ouverte | Pas de redémarrage surprise | Toujours | S G A | 🟡 | — |

---

## 9. Sécurité (jamais dans un profil)

| ID | Optimisation | Verdict | Src |
|---|---|---|---|
| V1 | VBS / Intégrité mémoire OFF | ⚠️ Gain de 2 à 10 % quand le CPU limite (selon les jeux), **mais FACEIT et Vanguard peuvent l'exiger**. **Grisé** si FACEIT ou Vanguard est installé ; sinon option avancée avec un gros avertissement. | S6, S7, S3, S1 |
| V2 | Mitigations Spectre/Meltdown OFF | ❌ Interdit | — |
| V3 | Defender, pare-feu, UAC, SmartScreen, TPM, Secure Boot | ❌ Jamais touchés | — |

---

## 10. Réparer les anciens tweaks (Hone, Atlas, WinUtil, scripts…)

| ID | Ce qu'on détecte | Action proposée | Profils | Classe |
|---|---|---|---|---|
| R1 | Services utiles désactivés par un ancien optimiseur : WSearch (recherche), XboxGipSvc (manettes Xbox), XblAuthManager (Game Pass), wuauserv/UsoSvc/BITS (mises à jour + Store), Spooler (si vraie imprimante), AppXSvc/ClipSVC (Store), TextInputManagementService | Remis au défaut Windows (liste à cocher) | G A | ✅ répare de vrais bugs |
| R2 | Options de démarrage dangereuses : `useplatformclock=yes` (force le HPET → plus de latence), `disabledynamictick`, `tscsyncpolicy`, `hypervisorlaunchtype=off` (casse VBS → problème FACEIT) | Remises par défaut | G A | ✅ |
| R3 | Fichier d'échange désactivé ou minuscule | Remis en automatique (évite les crashs « mémoire insuffisante ») | S G A | ✅ |
| R4 | Clés placebo laissées : Nagle (TcpAckFrequency/TCPNoDelay), SystemResponsiveness, NetworkThrottlingIndex, GlobalTimerResolutionRequests=1, Win32PrioritySeparation | Affichées comme « inutiles » ; option pour remettre le défaut (GlobalTimerResolutionRequests=1 peut augmenter conso et chauffe) | A | 🟡 |
| R5 | Plan d'alimentation tiers (ex. « Hone Ultimate Power Plan V5 ») | Remplacé par le plan Windows choisi en G1 (l'ancien reste dans la liste) | G A | 🟡 |
| R6 | Compression mémoire désactivée | Info | — | 🟡 |

---

## 11. ❌ Écartés : placebo, obsolète ou dangereux (PAS implémentés)

| Tweak | Pourquoi on ne le fait pas | Src |
|---|---|---|
| Résolution du timer globale, GlobalTimerResolutionRequests, `bcdedit useplatformtick/disabledynamictick`, HPET OFF | Depuis Windows 10 2004, la résolution est par processus, et Windows 11 l'ignore pour les fenêtres masquées. Le jeu demande déjà ce qu'il lui faut. Plus de conso, aucun gain prouvé. | S17, S5 |
| Win32PrioritySeparation (valeurs « 26 », « 2A »…) | Aucun benchmark reproductible | — |
| MMCSS « Games » (GPU Priority, Priority, Scheduling Category), SystemResponsiveness | La plupart des jeux ne s'inscrivent pas dans cette tâche MMCSS ; aucun gain mesuré | S18 |
| NetworkThrottlingIndex | Ne concerne que le traitement des paquets réseau pendant une lecture multimédia ; ne change pas le ping | S18 |
| Algorithme de Nagle (TcpAckFrequency, TCPNoDelay) | Ne concerne que TCP. CS2 et les serveurs Valve passent en **UDP** (Steam Datagram Relay). | S15 |
| « 20 % de bande passante réservée par QoS » | Mythe : rien n'est réservé sans stratégie QoS active | — |
| Couper IPv6 | Microsoft le déconseille (Windows est testé avec IPv6 ; une mauvaise valeur ajoute 5 s au démarrage) | S28 |
| Autotuning TCP OFF, ECN, timestamps, RSC, CTCP, BBR2 « pour le gaming » | Concerne TCP (téléchargements), pas l'UDP des jeux. Autotuning OFF fait baisser le débit. | — |
| Changer le MTU | 1500 est correct ; un mauvais MTU = fragmentation | — |
| Désactiver SysMain | Pas de gain mesuré sur SSD, lancements plus lents sur HDD. Atlas OS le garde aussi. | S5 |
| Désactiver Windows Search | Casse la recherche, 0 FPS | — |
| Vider Prefetch ou les caches de shaders régulièrement | Lancements plus lents, saccades | — |
| Désactiver le fichier d'échange / la compression mémoire | Risque de crash, aucun gain avec assez de RAM | — |
| LargeSystemCache, DisablePagingExecutive, SvcHostSplitThreshold | Réglages serveur ou d'une autre époque, pas de gain en jeu | — |
| Forcer le mode MSI / l'affinité des interruptions | GPU et cartes réseau modernes déjà en MSI ; une mauvaise affinité fait baisser les perfs | S5 |
| C-states / CPU idle OFF | Chaleur et conso, pas de gain garanti | S4 |
| Priorité CPU « Haute » via IFEO | Pas de gain prouvé, clé surveillée par les anti-cheats | — |
| Mitigations Spectre/Meltdown OFF | Interdit (sécurité) | — |
| « Nettoyeurs de RAM », vidage de la standby list | Windows gère déjà ; aucun gain mesuré | — |
| ULPS AMD | Ne concerne que le CrossFire | — |
| Couper le service d'optimisation de distribution ou Windows Update | Casse le Store et les mises à jour. On change seulement le mode P2P (N1). | S5 |
| Températures CPU/GPU via WinRing0 | Pilote noyau vulnérable, bloqué par Defender. Le programme n'embarque aucun pilote noyau. | — |
| Couper MPO « pour les FPS » | MPO réduit la latence en fenêtré. La clé `OverlayTestMode` n'est pas documentée et ne marche plus chez certains en 24H2+. Seulement en ⚠️ « réparer un scintillement ». | S10 |
| FSO OFF pour tout le système | Résultats variables. Seulement par jeu, en Perso (G17). | — |
| Couper HAGS « pour les FPS » sur une carte compatible | Casse la génération d'images ; neutre sinon | S25 |

---

## 12. ⚠️ Risqués : décochés, avertissement, jamais dans un profil

V1 (VBS/HVCI, grisé avec FACEIT/Vanguard) · SV7 (spouleur) · SV8 avec radio Bluetooth présente · SV9 sans confirmation Xbox · N9 (scan Wi-Fi) · C6 (corbeille, Windows.old, ResetBase) · C7 (caches de shaders) · suppression des applis pour les futurs comptes · **M1 : MPO OFF** (`OverlayTestMode=5`, méthode NVIDIA) seulement pour réparer scintillement ou écran noir, peut ne plus marcher en 24H2+.

---

## 13. Mesures avant/après

- **Système** : RAM utilisée au repos (après 2 min de calme), nombre de processus, services en cours, programmes au démarrage.
- **Réseau** : ping, jitter et perte (100 paquets) vers :
  - les relais Valve en Europe (liste lue en direct sur l'API publique Steam `GetSDRConfig?appid=730` : Francfort, Amsterdam, Paris, Stockholm, Varsovie, Vienne, Madrid, Londres…). Si un relais ne répond pas au ping → « non mesurable », jamais inventé ;
  - 1.1.1.1, 8.8.8.8, 9.9.9.9 et la box.
  - Bufferbloat : ping pendant un téléchargement de test (fichier de données, pas un exécutable).
- **FPS (option)** : PresentMon d'Intel (open source). **Le programme ne le télécharge pas** : tu le récupères sur la page GitHub officielle et tu indiques le `.exe`. Le programme lance une capture de 60 à 120 s sur `cs2.exe` → FPS moyen, 1 % low, 0,1 % low, régularité des frametimes.
- **Verdict honnête** : un écart plus petit que le bruit de mesure (±3 % FPS, ±2 ms de ping) s'affiche « aucun effet mesurable ».

---

## 14. Cas test : le PC de Thomas (détecté le 2026-12-01)

**Config** : Windows 11 Pro 25H2 (build 26200) · i5-9600K · ASUS TUF Z390-PLUS GAMING (Wi-Fi), BIOS 2808 de 2020 · **Radeon RX 590 (Polaris)**, pilote legacy 26.5.2 (à jour) · 2×8 Go Corsair DDR4 **3200 C16 qui tournent à 2133** (dual channel OK) · écran 1080p 75 Hz (réglé au max, OK) · NVMe Crucial P3 1 To + SSD SATA 240 Go · Ethernet Intel I219-V 1 Gbit/s · Wi-Fi + Bluetooth Intel · FACEIT AC + EAC · **Hone 1.5.6 installé**.

**Ce que le programme proposerait, du plus rentable au moins rentable :**

1. **D1 XMP** (dans le BIOS, à faire toi-même) : 2133 → 3200 MHz. Le plus gros gain de tout le tableau sur les 1 % low de CS2.
2. **G10/G11 Démarrage** : 12 programmes au démarrage, dont 3 qui enregistrent ou superposent en continu (Medal, Overwolf, AMD Instant Replay), plus Wallpaper Engine, Roblox, l'assistant Opera GX, Razer **et** SteelSeries, AMD Noise Suppression…
3. **G3 Game DVR** : encore activé → OFF.
4. **N3** « PCI Express Link Power Saving » encore ON sur l'I219-V → OFF (EEE est déjà OFF). **N1** P2P des mises à jour → OFF.
5. **R1 Réparer Hone** : WSearch, XboxGipSvc et XblAuthManager sont désactivés (recherche Windows et manettes Xbox cassées, Game Pass KO). Restent les clés placebo (Nagle sur 2 cartes, SystemResponsiveness=10, GlobalTimerResolutionRequests=1) et le plan Hone.
6. **Bloatware** présent : Météo, Solitaire, Obtenir de l'aide, Power Automate, Dev Home, Widgets (cochés) ; Spotify, Phone Link, Lecteur multimédia, Pense-bêtes, Alarmes, Enregistreur, Assistance rapide, Xbox (décochés).

**Non applicable chez toi (et c'est normal)** : HAGS (pas supporté par Polaris), SAM/ReBAR (RX 590 non compatible), Anti-Lag 2 dans CS2 (RDNA et plus) → utiliser **Anti-Lag classique dans Adrenalin**.
**À surveiller** : VBS est « activé mais pas en cours d'exécution ». FACEIT pourra l'exiger dans une prochaine vague → il faudra VT-d (IOMMU) dans le BIOS. Le programme ne propose donc jamais de couper VBS chez toi.
**Avec le futur i5-12400F** (carte LGA 1700) : ReBAR possible, mais seulement avec une future carte graphique RDNA 2 ou plus récente. Sur une carte mère DDR4 (B660/B760 DDR4), tu gardes ta RAM.

---

## 15. Choix techniques proposés pour l'étape 2

- **Nom** : ClutchTune (provisoire).
- **Techno** : C# / **.NET 10 LTS** (supporté jusqu'à fin 2028), WPF, single-file self-contained **win-x64**, environ 70 Mo, manifest `requireAdministrator`.
- **Catalogue de tweaks déclaratif** (JSON embarqué) : chaque tweak = conditions (build, édition, matériel détecté) + action + sauvegarde + restauration. Facile à tenir à jour sans réécrire le code.
- **Sécurité** : point de restauration + sauvegarde JSON avant toute modif, « Tout annuler » et annulation par catégorie, mode aperçu, log fichier.
- **Tests** : mode `--selftest` sans interface (applique un profil, vérifie, annule, compare l'état à la sauvegarde), lancé automatiquement dans Windows Sandbox.
- **Prérequis sur le PC de dev** : SDK .NET 10 absent (à installer via winget), Windows Sandbox pas activé (fonctionnalité Windows + redémarrage), `git` et `gh` présents.

---

## 16. Mise en œuvre (v1.0.0) : écarts avec le plan

- **Catalogue** : déclaratif, mais écrit en C# plutôt qu'en JSON. Les conditions de détection (« proposé si… ») sont du code vérifié à la compilation, au lieu d'un mini-langage dans un JSON.
- **G9 « Ne pas déranger en jeu »** : affiché en conseil (diagnostic D18) au lieu d'être appliqué. Windows stocke ce réglage dans un format interne non documenté : le modifier risquerait de casser les notifications.
- **G10/G11 (démarrage, enregistreurs)** : catégorie dédiée « Programmes au démarrage ». La désactivation passe par les clés StartupApproved, comme le Gestionnaire des tâches.
- **N9 (scan Wi-Fi)** : implémenté via l'API WLAN de Windows (état lu et restauré sans dépendre de la langue).
- **T8 Recall** : proposé seulement si un NPU est détecté (Copilot+ PC).
- **1 % low** : FPS moyen des 1 % d'images les plus lentes (et pas un simple centile), plus sensible aux saccades.
- **Tests** : la virtualisation (VT-x) est désactivée dans le BIOS du PC de dev, donc Windows Sandbox ne peut pas y tourner pour l'instant. L'autotest complet tourne dans une VM Windows Server 2025 de GitHub Actions à chaque version. `build.ps1 -Sandbox` est prêt pour le jour où VT-x sera activé.

---

## Sources

- **S1** FACEIT – Windows Security Requirements FAQ : https://support.faceit.com/hc/en-us/articles/23117181142556 (page bloquée aux robots ; contenu lu via les résumés de recherche)
- **S2** Esports Insider – FACEIT impose Windows 11 : https://esportsinsider.com/?p=215712 · Refrag – guide Secure Boot/TPM pour CS2 (déc. 2025) : https://refrag.gg/blog/cs2-secure-boot-tpm-guide
- **S3** Atlas OS – Sécurité (VBS, anti-cheats FACEIT/Vanguard) : https://atlasos.net/docs/atlas-configuration/security/
- **S4** Atlas OS – Réglages (P2P, CPU idle, Game Bar/FSO gardés) : https://atlasos.net/docs/atlas-configuration/settings/
- **S5** Atlas OS – Avancé (SysMain gardé, interruptions, Windows Update) : https://atlasos.net/docs/atlas-configuration/advanced/
- **S6** Tom's Hardware – VBS jusqu'à −10 % : https://www.tomshardware.com/news/windows-vbs-harms-performance-rtx-4090
- **S7** Neowin (tests ComputerBase) – VBS toujours pénalisant en 24H2 : https://www.neowin.net/news/microsofts-vbshvci-still-hurts-windows-11-performance-even-on-latest-versions
- **S8** TechSpot – Windows 11 25H2 vs Windows 10 en jeu : https://www.techspot.com/article/3081-windows-11-vs-windows-10-gaming/
- **S9** Microsoft – Optimisations pour les jeux fenêtrés : https://support.microsoft.com/en-us/topic/3f006843-2c7e-4ed0-9a5e-f9389e535952
- **S10** MPO en 24H2 : https://learn.microsoft.com/en-us/answers/questions/3881462/how-can-i-disable-windows-mpo-in-2025-(24h2-window · https://www.techpowerup.com/forums/threads/disabling-mpo-multiplane-overlay-in-2025.331858/
- **S11** AMD – Adrenalin 26.5.2 Polaris/Vega : https://www.amd.com/en/resources/support-articles/release-notes/RN-RAD-WIN-26-5-2-polaris-vega.html
- **S12** AMD Anti-Lag 2 : https://www.amd.com/en/products/software/adrenalin/radeon-software-anti-lag.html · Tom's Hardware (CS2) : https://www.tomshardware.com/pc-components/gpu-drivers/amd-introduces-radeon-anti-lag-2-with-full-integration-for-counter-strike-2-the-nvidia-reflex-alternative-shouldnt-trigger-cheating-bans-this-time
- **S13** HAGS chez AMD : https://www.tomshardware.com/pc-components/gpu-drivers/amd-finally-adds-hardware-accelerated-gpu-scheduling-support-to-some-of-its-gpus-three-years-after-the-feature-first-debuted-in-windows · https://www.amd.com/en/support/kb/release-notes/rn-rad-win-24-1-1
- **S14** Mémoire et CS2 : https://techpowerup.com/review/g-skill-trident-z5-royal-ddr5-8000-48gb-cl40/17.html · https://www.pcgamer.com/hardware/memory/rampocalypse-be-damned-ive-tested-a-range-of-games-to-see-if-slow-ddr5-will-ruin-my-gaming-experience
- **S15** Valve – Steam Datagram Relay (UDP) : https://developer.valvesoftware.com/wiki/Steam_Datagram_Relay · https://partner.steamgames.com/doc/features/multiplayer/steamdatagramrelay
- **S16** API GetSDRConfig : https://www.github.com/Jyben/csgo-mm-server-picker/issues/92
- **S17** Microsoft – timeBeginPeriod : https://learn.microsoft.com/en-us/windows/win32/api/timeapi/nf-timeapi-timebeginperiod
- **S18** Microsoft – MMCSS : https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service
- **S19** Microsoft – Optimisation de distribution : https://learn.microsoft.com/en-us/windows/deployment/do/waas-delivery-optimization-reference
- **S20** WinUtil (Chris Titus) : https://github.com/ChrisTitusTech/winutil · https://christitus.com/winutil-in-2026/
- **S21** Hone (méthode auto-déclarée, aucune donnée publiée) : https://hone.gg/research/how-an-optimization-gets-added-to-hone
- **S22** Intel Arc et ReBAR : https://game.intel.com/stories/intel-arc-graphics-resizable-bar/ · https://techpowerup.com/review/intel-arc-a770-pcie-3-resizable-bar/30.html
- **S23** Ryzen X3D bi-CCD et plan Utilisation normale : https://windowsforum.com/news/amd-ryzen-dual-ccd-x3d-gaming-why-windows-balanced-power-plan-matters.449796/ · https://hwbusters.com/cpu/amd-ryzen-9-7950x3d-core-parking-problem-solution/
- **S24** Performances optimales et Modern Standby : https://www.ghacks.net/2024/12/04/how-to-enable-the-ultimate-performance-plan-in-windows-11/
- **S25** HAGS requis pour la génération d'images DLSS : https://www.tomshardware.com/how-to/enable-frame-generation-windows-10 · https://support.nixxes.com/hc/en-us/articles/48432027293971-How-to-use-DLSS-Frame-Generation
- **S26** Microsoft – Policy CSP Update (ExcludeWUDriversInQualityUpdate) : https://learn.microsoft.com/windows/client-management/mdm/policy-csp-update
- **S27** Microsoft – Gérer Recall : https://learn.microsoft.com/en-us/windows/client-management/manage-recall · https://learn.microsoft.com/windows/client-management/mdm/policy-csp-windowsai
- **S28** Microsoft – IPv6 (préférer IPv4 plutôt que couper) : https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/configure-ipv6-in-windows
