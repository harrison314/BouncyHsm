# Two designs for the web interface

Proposals for discussion, drawn against main at feecf4b. They are not built screens. Slots, keys and serials are made up.

## Design A, close to today

Bootstrap's bordered cards, grey title strips and outlined buttons, tidied.

Why:

- It is the smaller change: cards, title strips and most buttons stay where people know them.
- It stays close to plain Bootstrap, so there is less CSS to look after.
- Slots is shorter: four slots take 976 px instead of B's 1097.

What it costs:

- Frames and outlined buttons compete, so no one thing on a card stands out.
- On PKCS the label is shown twice, in the title and as CKA_LABEL.

## Design B, quieter

White cards on a pale grey ground, no frames, the label as each card's headline.

Why:

- The label is what you look for, so it is the biggest thing on the card and is shown once.
- With fewer lines, colour is left for what differs (True, plug state) and for actions.
- One content width keeps a name and its buttons close together on a wide screen.

What it costs:

- It looks less like today's app and needs more of its own CSS.
- Slots is 12% taller with the same data.
- Unplug turns from red to blue, and the chip picture, the same on every slot, is gone.

Both keep the logo, the menu, Bootstrap's blue and red, and every action. Parts of one can go into the other.

## PKCS

Today:

![PKCS today](pkcs-today.webp)

Design A:

![PKCS, design A](pkcs-a.webp)

Design B:

![PKCS, design B](pkcs-b.webp)

## Slot detail

Today:

![Slot detail today](detail-today.webp)

Design A:

![Slot detail, design A](detail-a.webp)

Design B:

![Slot detail, design B](detail-b.webp)

## Slots

Today:

![Slots today](slots-today.webp)

Design A:

![Slots, design A](slots-a.webp)

Design B:

![Slots, design B](slots-b.webp)

## Icons, for either design

Today:

![Icons today](icons-today.webp)

Redrawn:

![Redrawn icons](icons-redrawn.webp)
