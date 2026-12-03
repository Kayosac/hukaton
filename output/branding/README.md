# Логотип LURK

![Главное меню LURK в Unity Play Mode](main-menu.png)

[Логотип меню](../../hukaton/Assets/Content/UI/Branding/LurkLogo.png) · [Рубашка карт](../../hukaton/Assets/Decks/Art/Backs/LurkCardBack.png) · [Логотип загрузки игрового ПК](../../hukaton/Assets/Computer/Art/Ui/pc_logo.png) · [Атлас телефона](../../hukaton/Assets/SpecialItems/Art/Phone/PhoneUi.png)

| Ресурс | Размер | Использование |
| --- | --- | --- |
| Логотип | 1997 × 788 | Прозрачный спрайт главного меню. Блик, спиральная карта и билет с монетой входят в рисунок. |
| Рубашка | 1024 × 1536 | Новая надпись в исходной потёртой рамке. Альфа исходной карты сохранена пиксель в пиксель. |
| Загрузка ПК | 260 × 103 | Уменьшенная версия того же логотипа. |
| Телефон | 2048 × 1024 | Символ 54 × 54, последний символ на ленте и пять видимых фрагментов символа на готовых экранах. |

На телефоне отдельный символ и соответствующая ячейка ленты совпадают по RGBA. Вне семи обновлённых областей атлас побайтно совпадает с исходным. Сохранён Unity fileID символа `1544167935` и GUID обеих переименованных текстур.

## Исходные запросы для ImageGen

Оба исходника нарисованы встроенным ImageGen по прежним игровым текстурам. Логотип с прозрачностью использован во всех размерах. Для рубашки сначала восстановлен фон под буквами, затем поверх него помещён тот же логотип.

### Надпись

> Game wordmark redraw for an existing indie dungeon card game. The supplied image is the style and composition reference. Replace ALL lettering with the exact four uppercase Latin letters “LURK”, spelled L U R K in that order, forming a single easily read horizontal word. The monumental, right-leaning chunky fantasy arcade capitals have sculpted cream high planes, muted sage middle, a narrow salmon glint across the faces, lilac below, deep plum bevels and a dark pixel-stepped silhouette. Retain the reference’s visible stepped pixel edges and restrained hand-dithered shading. Strong and clear L foot, round bottom U, R with a distinct counter and diagonal leg, and clear K with two diagonal arms. Give all four letters their own legible silhouette. Use the reference’s small four-point white glint at top left, a little tan spiral card tucked behind the inner letters, and a coral ticket with a coin at lower right, held clear of the important strokes. Overall lettering fills a wide low landscape frame around 2.5:1 ink aspect; modest transparent margin all around, centered. Genuine transparent background outside the mark and in spaces between letters. No ground, backing plaque, additional text or new pictorial elements. This is the final production-ready standalone logo.

### Фон рубашки

> Precise restoration for a game texture. Edit the supplied portrait card back by erasing its large central lettering sticker in its entirety: all letters, white glint, small tan spiral ticket, red ticket, thick purple extrusion, sticker edge and shadow. Restore underneath it the same original deep dark-plum lightly worn paper texture and complete the simple ellipse of broken sage and lavender pixel dither behind it. Leave the center of that oval as empty dark plum paper so lettering can be placed there later. Keep the exact 2:3 portrait framing, palette, original worn gold parchment border, geometric corners, coral ribbon trim, dark green diagonal corner stripes, margins and figure scale. Keep the card full bleed precisely as in the source. No text, symbols or new decorations in the center. Aim for exact pixel registration to reference for surrounding design.
