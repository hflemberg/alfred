# Kommentarer på posteringer (mockup)

- A transaction without a receipt has a comment icon; it sits to the right of the receipt tag and is filled when there is a comment. The icon opens a popup pointing at it, with a text field and Gem. Saving an empty field removes the comment.
- Attaching a receipt, automatically or by hand, moves the comment to the receipt's comment for the whole receipt. An existing receipt comment is kept and the moved one goes on a new line. Nothing is shortened.
- While a receipt is attached the transaction has no comment and no icon. Removing the match leaves the comment on the receipt.
- A matched transaction's receipt popup has **Åbn kvittering**. Back from the receipt returns to the line on the account.
- **Kør automatisk match** under "Mockup: vis tilstande" exists only in the mockup, to try the automatic route.

## Link mellem posteringer

Fx en gave til 100 kr. betalt fra én konto, hvor en ven sender 50 kr. til en anden: linket viser senere, hvilken udgift der bliver refunderet.

- Each line has **+ Link** before the receipt tag, with or without a receipt. A line reads: link tag, Kvittering tag, comment icon.
- The empty tag opens a popup with an account drop-down, preset to the line's account, over a table of date, text and amount. The line itself and already linked transactions are not offered.
- Next to the account, **Vis** narrows the list to **Indbetalinger** or **Udbetalinger**; the default is **Alle posteringer**. The choice stays when the account changes while the popup is open.
- A link goes both ways and both lines show **✓ Link**. A transaction has at most one link.
- The filled tag shows the linked transaction with account, date, text and amount, **Gå til posteringen** and **Fjern link**, which removes it from both.
- No sums, reports or suggestions.
