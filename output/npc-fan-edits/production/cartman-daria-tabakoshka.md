# Картман, Дарья и Табакошка

У Картмана на берете тёмно-бирюзовый околыш и небольшая латунная брошь. У Дарьи узкая бронзовая оправа со скруглёнными углами. У Табакошки короткая глиняная трубка с тонким завитком дыма. На рисунке ниже — базовые кадры из игровых атласов.

![Три посетителя спереди в полный рост](fronts-cartman-daria-tabakoshka.png)

## Пять состояний каждого посетителя

![Спереди, сзади, недовольство, радость и гнев](visitors-cartman-daria-tabakoshka.png)

| Персонаж | Утверждённый вид спереди | Мастер-атлас PNG | Отдельные спрайты и маски | Атлас для Unity | Проверка импорта |
|---|---|---|---|---|---|
| Картман | [PNG](../front-v1/CartmanNoble-front.png) | [3702 × 2626](CartmanNoble/CartmanNobleAtlas.png) | [Манифест](CartmanNoble/manifest.json) | [1024 × 1024](../../../hukaton/Assets/Content/NPCs/CartmanNoble/CartmanNobleAtlas.png) | [Манифест Unity](../../../hukaton/Assets/Content/NPCs/CartmanNoble/manifest.json) |
| Дарья | [PNG](../front-v1/DariaCrusader-front.png) | [3213 × 3040](DariaCrusader/DariaCrusaderAtlas.png) | [Манифест](DariaCrusader/manifest.json) | [1024 × 512](../../../hukaton/Assets/Content/NPCs/DariaCrusader/DariaCrusaderAtlas.png) | [Манифест Unity](../../../hukaton/Assets/Content/NPCs/DariaCrusader/manifest.json) |
| Табакошка | [PNG](../front-v1/Tabakoshka-front.png) | [3597 × 2644](Tabakoshka/TabakoshkaAtlas.png) | [Манифест](Tabakoshka/manifest.json) | [256 × 2048](../../../hukaton/Assets/Content/NPCs/Tabakoshka/TabakoshkaAtlas.png) | [Манифест Unity](../../../hukaton/Assets/Content/NPCs/Tabakoshka/manifest.json) |

У каждого мастер-атласа сетка 3 × 2. Занятые ячейки побайтно совпадают с пятью отдельными RGBA-спрайтами. Шестая ячейка полностью прозрачна. Размер ячейки Картмана — 1234 × 1313, Дарьи — 1071 × 1520, Табакошки — 1199 × 1322. Все выражения лица используют одну спину своего персонажа.

## Проверка в Unity

В Unity 6000.3.21f1 на префабе каждого посетителя проверены приход к прилавку, четыре выражения лица и поворот спиной при уходе. Высота ступней совпала во всех состояниях. Игровые прямоугольники, идентификаторы и привязки к списку посетителей сохранены. Проверка прошла в Edit Mode в изолированных сценах префабов. Силуэт каждой текстуры, считанной обратно с GPU, совпал с PNG по всем пикселям при пороге непрозрачности 50%.

Для эмоций взяты исходные рисунки глаз и рта каждого персонажа. Они перенесены через отдельные маски с учётом дужек очков и мундштука. Во всех девяти выражениях альфа-канал совпал с базовым видом целиком, а за пределами масок совпали все четыре канала изображения.

<details>
<summary>Референсы и задания для встроенного ImageGen</summary>

Для передних видов использованы принятые правки первой серии. [Сравнение трёх персонажей до и после правок](../front-v1/comparison-2.png)

Общее начало заданий для видов спереди

> Precise-object-edit of an EXISTING game sprite, minor regional correction, not new concept art. Image 1 is the exact target and its linework, palette, proportions, pose, front view and all existing pixels are locked except for the specifically named detail below. Image 2 is only the project's black-ink line weight guide. Do NOT imitate its peasant character or turn the sprite toward a different angle. Retain the same precise drawing and bounding proportions as Image 1; perform this as a tiny local inpaint. Return just the one complete original full body including feet, on clean true RGBA transparency. No additions, text, floor or checkerboard.

**Картман-вельможа**

> Only edit the blue-green cap. Remove the yellow pompom and continue the cap's natural top contour there. Remove its contrasting yellow stripe, filling that turned band in a slightly deeper petrol teal than the cap. Attach one small aged-brass DIAMOND brooch at the side of the cap near image left. Keep the current cap volume recognizably that of the same small medieval beret. Keep the entire round boy, same face, eyes, full cheeks, hair below hat, red fur-trimmed doublet, wine glass, hands and shoes identical.

**Дарья-крестоносица**

> Change only the two spectacle frames and their bridge. Replace the two perfectly circular heavy black rims with low, softly rectangular near-horizontal bronze frames with visibly flattened top and bottom edges and rounded corners, original width and center line at the eyes. The eye-lids and pupils stay in precisely the same place and have the same dry expression. Rebuild just the tiny bits of skin under the old rims. Keep face outline, dark hair and fringe, mouth, mail, white tabard and shield, entire pose untouched. No new eyebrows or highlights.

**Табакошка**

> Change only what is held in the corner of her mouth. Replace the straight little white paper cigarette by a little medieval clay smoking pipe pointing the same way: short slender dark bent stem from the same lip corner with a SMALL but clearly visible ochre terracotta bowl angled upward at its outer tip. A single delicate wisp of smoke rises gently from the bowl. No white cigarette shaft. Keep the catgirl, face, mouth except exact contact point, sleepy expression, shaggy pale hair, ears, curled tail, patched shirt, trousers and boots exactly unchanged.

Для каждого вида сзади первым изображением служил крупный фрагмент исходной спины, вторым — утверждённый вид спереди, третьим — рисунок крестьянина с образцом линии. Для всех трёх включена прозрачность. Готовый фрагмент совмещён с исходной спиной по контуру волос и месту крепления аксессуара.

**Картман**

> Precise-object-edit, transparent 2D game sprite patch. IMAGE 1 is the exact small DETAIL CROP to edit and return. Image 2 is the matched full FRONT, reference for the one accessory. Image 3 is only an ink/style guide. This is the REAR of a portly merchant. Replace only the teal beret: remove the yellow pom-pom completely leaving transparent space where it was, continue the existing crown contour naturally, and replace the yellow lower band by the same dark muted teal band on the approved front beret in image 2. Keep the same rounded cap, thick uneven dark outline, few curved stitching strokes. The small diamond-shaped folded brass brooch from the front sits at the wearer's side, so only a small foreshortened sliver shows at the extreme screen-RIGHT edge of the band when viewed from here. Keep exactly the original rear hairline, locks, neck, face-free back, margins, and identical crop cuts. Output exactly the fragment in image 1 with the same framing and orientation, no full-body redraw. Flat hand-inked muted colors, original proportions, genuine alpha everywhere outside the depicted piece.

**Дарья**

> Precise-object-edit, transparent 2D game sprite patch. IMAGE 1 is the exact small DETAIL CROP to edit and return. Image 2 is the matched full FRONT, reference for the one accessory. Image 3 is only an ink/style guide. This is the strict REAR, zoomed on the tiny ear and outer edge of the spectacles peeking to the LEFT of long dark chestnut hair. Change ONLY the tiny black circular glasses projection to a slim dark bronze side piece with an almost vertical flattened rounded-rectangular edge and a short straight temple reaching the ear, consistent with the approved front glasses in image 2. Keep the ear, its outlines, the precise hair shape and crop exactly. This is only the millimetres of rim seen beyond the hair from behind. Keep the face concealed and do not turn the head or show eyes or complete front lenses. Output exactly the fragment in image 1 with the same framing and orientation, no full-body redraw. Flat hand-inked muted colors, original proportions, genuine alpha everywhere outside the depicted piece.

**Табакошка**

> Precise-object-edit, transparent 2D game sprite patch. IMAGE 1 is the exact small DETAIL CROP to edit and return. Image 2 is the matched full FRONT, reference for the one accessory. Image 3 is only an ink/style guide. This is the REAR, a close-up of the existing pale shaggy cat-person with the left edge of the head showing. Replace only the visible short white cigarette on image LEFT with the matching small bent brown-stem clay pipe seen in the approved front. The stem emerges from under the same hair on image RIGHT and extends left to the small ochre clay bowl, open-side-up at its far LEFT. One thin dark hand-drawn smoke curl just above bowl. Match modest scale to the pipe in image 2. Keep all shaggy locks, outlines, hair tips, existing posture, and crop. No face is visible from this angle. Output exactly the fragment in image 1 with the same framing and orientation, no full-body redraw. Flat hand-inked muted colors, original proportions, genuine alpha everywhere outside the depicted piece.

</details>
