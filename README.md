# CatchMyFlow

Enregistrement local d’une fenêtre sous Windows 11 x64. Le MKV contient l’image en H.264 et une piste AAC stéréo à 48 kHz. Aucune connexion réseau nécessaire.

## Utilisation

1. Si tu utilises le ZIP, extrais-le d’abord. Garde CatchMyFlow.exe et FlowCapture.dll ensemble.
2. Ouvre la vidéo, puis lance CatchMyFlow.exe. Dans le projet local, il se trouve dans le dossier bin.
3. Choisis la fenêtre. La flèche circulaire actualise la liste.
4. Clique sur **Parcourir…** pour choisir le dossier de sortie. Le chemin est mémorisé dans %LOCALAPPDATA%\CatchMyFlow\folder.txt. Par défaut, les captures vont dans le sous-dossier CatchMyFlow de tes Vidéos.
5. Pour une partie à 60 images/s, sélectionne **60**. Si tu ne connais pas la cadence, laisse **Auto**.
6. Clique sur **RECORD** et attends que la minuterie démarre. Les barres indiquent le niveau sonore.
7. Utilise **PAUSE** puis **REPRENDRE** autant de fois que nécessaire. Si le raccourci **Ctrl + Alt + P** s’affiche, il fonctionne aussi depuis le jeu. CatchMyFlow réserve ce raccourci uniquement pendant la capture, s’il est disponible.
8. Clique sur **STOP** puis sur **Afficher le fichier**. Tu peux arrêter directement pendant une pause. Un seul MKV contient les passages conservés, sans trou dans le son ou l’image.

Tu peux réduire CatchMyFlow. Garde la fenêtre filmée ouverte et non minimisée. Sa fermeture ou sa réduction arrête la capture et finalise le MKV. Fermer CatchMyFlow pendant une capture déclenche aussi la finalisation.

## Résolution et cadence

L’application utilise les dimensions en pixels de la zone intérieure de la fenêtre au démarrage, hors cadre et barre de titre Windows. Une dimension impaire est complétée par un pixel pour l’encodage H.264. La résolution interne du moteur de jeu peut être différente, par exemple si le jeu utilise le DLSS. Garde la taille de fenêtre stable pendant la capture. Pour les jeux, privilégie le mode fenêtré sans bordure.

- **Auto** observe les changements d’image pendant environ une seconde avant de démarrer. Cette seconde est exclue du fichier. Le logiciel estime une cadence standard puis la garde jusqu’au STOP. Une mesure incertaine donne 60 i/s. Un menu à 30 i/s peut entraîner une capture à 30 i/s pour toute la partie.
- **30, 60 ou 120** fixe la cadence du MKV avant RECORD. Le choix manuel évite la phase de mesure. Le 120 i/s nécessite une source et un PC capables de suivre.
- Le compteur « distinctes » estime combien d’images ont changé sur la dernière seconde enregistrée. Il compare un échantillon de pixels. Il peut afficher zéro sur un écran fixe. La cadence du MKV reste constante et les images manquantes sont répétées. Ce compteur ne mesure pas directement les FPS internes du jeu.

## Son et compatibilité

- Windows fournit le son du processus sélectionné et de ses processus enfants. Le micro et les autres applications sont exclus. Dans un navigateur, plusieurs fenêtres ou onglets peuvent partager les mêmes processus audio. Coupe le son des autres onglets si besoin.
- Windows peut afficher un contour de capture. Si le service de capture Windows manque, le mode de secours utilise PrintWindow. Selon le jeu, ce mode peut fournir moins d’images, rester noir ou se figer. Les vidéos protégées peuvent également apparaître noires.
- L’encodeur NVIDIA NVENC est détecté au démarrage de la première capture. FFmpeg utilise libx264 sur le processeur si NVENC est indisponible. En cas de surcharge, réduis les dimensions de la fenêtre.
- FFmpeg est requis et reste séparé. L’application le cherche à côté de son exécutable, dans ffmpeg\bin, sous Program Files (x86) ou Program Files dans ffmpeg\bin, puis dans le PATH. Le PC de développement possède déjà FFmpeg.

## Compilation et vérifications

Les sources sont à la racine du projet, ou dans Sources pour la version ZIP. Exécuter build.cmd depuis ce dossier. Prérequis de compilation : Visual Studio Build Tools avec MSVC x64, SDK Windows 10.0.26100 incluant C++/WinRT et .NET Framework 4.8. Les fichiers générés se trouvent dans bin.

Pour vérifier l’interface et l’enregistrement, lancer tests\run.cmd après compilation. Les tests lancent FFplay sur une mire animée avec une tonalité très faible, enregistrent uniquement cette fenêtre puis contrôlent une source muette. Ils utilisent FFplay et FFprobe dans le dossier FFmpeg du PC de développement. Les sorties de test restent dans build.
