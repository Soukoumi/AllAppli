# AllAppli

AllAppli est un launcher Windows local et personnalisable qui réunit jeux et applications dans une interface plein écran inspirée des consoles de salon, sans reprendre l’identité visuelle d’une console existante.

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
- **Plein écran ou fenêtré**, réduction et retour au bureau accessibles à tout moment.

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
| Ctrl+Q | Quitter AllAppli |

## Données et confidentialité

Les réglages, ajouts manuels et favoris sont stockés localement dans :

```text
%LOCALAPPDATA%\AllAppli\settings.json
```

La détection reste locale et ne demande aucun identifiant de boutique. Le téléchargement des pochettes contacte uniquement les domaines HTTPS officiels nécessaires, sans transmettre la liste complète de la bibliothèque. Le démarrage automatique utilise la clé `Run` du compte Windows actuel et ne nécessite pas de droits administrateur.

## Compilation

Le projet cible **.NET 9 / WPF pour Windows**.

```powershell
dotnet publish src/AllAppli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

L’exécutable généré est `publish\AllAppli.exe`. Pour activer le démarrage automatique, conserve l’application dans un dossier stable plutôt que dans une archive ou un dossier temporaire.

## Limites de la première version

- Les pochettes en ligne sont limitées à 40 éléments par scan et aux domaines HTTPS officiels pris en charge. Une connexion est nécessaire lors du premier téléchargement ; ensuite le cache local est utilisé.
- Les jeux Microsoft Store/Xbox ne sont pas encore détectés.
- Les noms du nouveau format Epic reposent sur le dossier d’installation lorsque Epic ne fournit pas de nom d’affichage.
- Les contrôles à la manette ne sont pas encore implémentés ; le clavier et la souris sont pris en charge.
