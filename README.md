# AllAppli

Des petits plus posés directement sur ton bureau Windows. Pas de fenêtre à ouvrir : les widgets sont là dès que ton PC démarre, sous tes fenêtres, comme s'ils faisaient partie de Windows.

## Les widgets

- **Photo** : clique sur le « + » pour mettre l'image que tu veux.
- **Raccourci** : clique sur le « + » pour choisir une appli ou un jeu, puis clique dessus pour l'ouvrir.
- **Horloge** : l'heure et la date.
- **Musique** : ce qui joue en ce moment (Spotify, navigateur…), avec la pochette, pause, suivant et précédent.
- **Calendrier** : le mois en cours, avec aujourd'hui en couleur.
- **Notes** : écris ce que tu veux, c'est enregistré tout seul.

## Comment ça marche

- **Déplacer** : attrape un widget et glisse-le où tu veux.
- **Changer** : clic droit sur un widget pour choisir sa taille, sa couleur (Nuit, Clair, Rose, Océan), changer la photo, ajouter un autre widget ou le retirer.
- **L'icône près de l'horloge** permet d'ajouter un widget, de les verrouiller, de choisir si AllAppli se lance avec Windows, ou de quitter.

AllAppli se lance tout seul à l'ouverture de ta session. Tout reste sur ton PC, dans `%LocalAppData%\AllAppli\widgets.json`.

## Compiler

Il faut le SDK .NET 9 sur Windows 10 (1809) ou Windows 11.

```powershell
dotnet publish src/AllAppli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```
