# XIV Mount Preview

Ever thrown something away thinking its just trash *(like the Gobwalker cog)* and realised later that was a mount? I haven't but plenty of friends have. 

Or wondered what the heck a *Petalodus* is and what does it look like? *Nobody ever guessed it is a shark with legs*

*Heavily inspired in [Simple Tweaks](https://github.com/Caraxi/SimpleTweaksPlugin)'s Painting previews. Borrowing some of the implementation for drawing mount artwork in the tooltip*

<p float="left">
<img width="300"  alt="image" src="https://github.com/user-attachments/assets/1d1cc09a-6c75-40b0-89ac-f748861a266e" /><img width="500" alt="image" src="https://github.com/user-attachments/assets/bacbbf22-c747-4691-b1d1-a32760f57316" />
</p>

### Configuring
THeres not a lot to configure, but you can disable either the icons or the artwork. As well as adjust the size of the artwork. 

Use `/mountpreview`

<img width="319" height="118" alt="image" src="https://github.com/user-attachments/assets/4da43f7f-f898-4a51-913a-2c331073b6ad" />

### Installation

For now, custom repo it is
```
https://gist.githubusercontent.com/andromika/80cf08ae41dc678cb222cb1306723865/raw/157be08547953213539c55b99cc8f51d198370bb/pluginmaster.json
```

### Known Issues
 - Icon replacement doesn't work everywhere, these need to be added on a per-case basis and for now only inventory and needgreed window work. Marketboard icons arent replaced yet (tooltip works just fine though)
 - There's some flickering sometimes in the inventory icons sometimes, remntants of me trying to figure out the underlying inventory ordering and display, that will be fixed eventually.
 - 

### TODO
 - "Streamer mode", add an alternative preview window that does not draw directly into the game's native UI but in a separate dalamud window
