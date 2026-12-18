# AllAppli

AllAppli est une interface Windows locale et personnalisable qui réunit jeux et applications dans un environnement plein écran inspiré des consoles de salon, sans reprendre l’identité visuelle d’une console existante. Elle peut fonctionner comme launcher classique ou remplacer le bureau Windows pour le compte courant.

## Première application : le launcher

- **Cinématique de bienvenue** avec le nom de l’utilisateur Windows, activable et passable avec Entrée, Échap ou un bouton.
- **Accueil immersif** avec sélection mise en avant, grande pochette, zone de lancement et bibliothèque horizontale.
- **Jeux** détectés depuis Steam, Epic Games et GOG, avec prise en charge des anciens et nouveaux fichiers d’installation Epic.
- **Pochettes officielles** lues depuis le cache local ou téléchargées depuis les domaines HTTPS de Steam et Epic, puis mises en cache.
- **Images personnalisées** au format PNG, JPG ou BMP pour chaque jeu, avec retour possible à l’image automatique.
- **Applications** détectées depuis les raccourcis du menu Démarrer, séparées des jeux.
- **Ajouts manuels** d’exécutables et de raccourcis pour compléter la bibliothèque.
- **Favoris et recherche** pour retrouver rapidement les éléments importants.
- **Personnalisation** avec quatre ambiances (Nébuleuse, Minuit, Forêt et Braise) et trois couleurs d’accent (Lagune, Ambre et Corail).
- **Démarrage automatique après la connexion Windows**, activable ou désactivable dans les réglages. AllAppli ne contourne pas l’écran de mot de passe et ne démarre pas avant l’ouverture de session.
- **Mode PC complet réversible** : AllAppli peut devenir le shell de la session utilisateur à la place du bureau Explorer, avec restauration intégrée.
- **Espace de travail intégré** : les fenêtres compatibles s’ouvrent dans AllAppli, avec onglets d’applications, retour à l’accueil sans fermeture et sortie en fenêtre indépendante.
- **Plein écran ou fenêtré**, réduction et retour au bureau accessibles à tout moment en mode launcher.

## Mode PC complet

Le mode est désactivé par défaut. Pour l’activer, ouvre **Réglages > Interface du PC > Activer le mode PC complet**, confirme, puis ferme et rouvre ta session Windows. AllAppli démarrera après le mot de passe comme interface principale du PC.

Cette option utilise uniquement la valeur `Shell` sous `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon`. Elle ne modifie ni le shell des autres utilisateurs, ni la clé système `HKLM`, ni le mot de passe Windows. Aucun droit administrateur n’est nécessaire.

Avant l’activation, AllAppli sauvegarde dans `settings.json` la valeur shell précédente et le réglage de démarrage automatique. La clé `Run` d’AllAppli est retirée pendant le mode shell afin d’éviter un double lancement.

Pour revenir au bureau classique :

- utilise **Réglages > Interface du PC > Revenir au bureau Windows** ;
- ou presse **Ctrl+Maj+F12**, même pendant la cinématique ;
- en mode PC complet, **Quitter**, **Ctrl+Q** et **Alt+F4** restaurent aussi le bureau au lieu de laisser la session sans interface.

Le retour restaure la configuration shell précédente, réactive le démarrage automatique si nécessaire, lance `explorer.exe` et ferme AllAppli. Si l’application ne peut plus s’ouvrir, utilise **Ctrl+Alt+Suppr > Gestionnaire des tâches > Exécuter une nouvelle tâche**, puis `explorer.exe`. La commande `"C:\chemin\AllAppli.exe" --restore-windows` restaure aussi la configuration sans ouvrir l’interface.

**Important :** conserve `AllAppli.exe` dans un dossier stable avant d’activer ce mode. Si tu le déplaces, rouvre-le une fois depuis son nouvel emplacement pour actualiser la commande enregistrée, ou désactive d’abord le mode PC complet.

## Espace de travail intégré

En mode PC complet, le lancement d’un jeu ou d’une application ouvre automatiquement la vue **En cours**. AllAppli suit le processus, recherche sa fenêtre principale et tente de l’héberger dans sa propre interface, sans la barre de titre Windows classique.

- **Onglets En cours** : passer d’une application à une autre.
- **Accueil** : revenir à la bibliothèque sans fermer les applications.
- **Fenêtrer** : sortir l’application active d’AllAppli sans la fermer.
- **Fermer l’application** : envoyer une demande de fermeture normale, sans tuer le processus.
- **Ctrl+Maj+F12** : raccourci global qui détache les fenêtres intégrées et restaure Windows, même lorsqu’une application a le focus clavier.

Toutes les fenêtres ne supportent pas l’hébergement Win32. Les applications Microsoft Store, les lanceurs qui créent d’autres processus, certains jeux en plein écran exclusif et certains overlays peuvent rester en fenêtre indépendante. Dans ce cas, AllAppli affiche un état explicite et le bouton **Afficher la fenêtre indépendante** ; il ne prétend pas que l’intégration a réussi.

Le retour au bureau Windows détache les applications encore intégrées et restaure leurs styles et positions d’origine avant de lancer Explorer.

## Commandes

| Commande | Action |
| --- | --- |
| Flèches | Naviguer entre les tuiles |
| Entrée | Lancer la sélection |
| Double-clic | Lancer une tuile |
| Molette sur l’accueil | Faire défiler horizontalement les jeux |
| F5 | Scanner à nouveau |
| F11 | Basculer plein écran / fenêtré |
| Échap | Revenir à l’accueil ou quitter le plein écran |
| Ctrl+Q | Quitter, ou revenir au bureau en mode PC complet |
| Ctrl+Maj+F12 | Restaurer immédiatement le bureau Windows |

## Données et confidentialité

Les réglages, ajouts manuels et favoris sont stockés localement dans :

```text
%LOCALAPPDATA%\AllAppli\settings.json
```

La détection reste locale et ne demande aucun identifiant de boutique. Le téléchargement des pochettes contacte uniquement les domaines HTTPS officiels nécessaires, sans transmettre la liste complète de la bibliothèque. Le démarrage automatique et le mode PC complet modifient uniquement des clés du compte Windows actuel et ne nécessitent pas de droits administrateur.

## Compilation

Le projet cible **.NET 9 / WPF pour Windows**.

```powershell
dotnet publish src/AllAppli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

L’exécutable généré est `publish\AllAppli.exe`. Pour activer le démarrage automatique ou le mode PC complet, conserve l’application dans un dossier stable plutôt que dans une archive ou un dossier temporaire.

## Limites de la première version

- Les pochettes en ligne sont limitées à 40 éléments par scan et aux domaines HTTPS officiels pris en charge. Une connexion est nécessaire lors du premier téléchargement ; ensuite le cache local est utilisé.
- Les jeux Microsoft Store/Xbox ne sont pas encore détectés.
- Les noms du nouveau format Epic reposent sur le dossier d’installation lorsque Epic ne fournit pas de nom d’affichage.
- Les contrôles à la manette ne sont pas encore implémentés ; le clavier et la souris sont pris en charge.
