# BusinessLite Windows visual review
Baseline: [native Windows build 1a7965d](https://github.com/dharmendra1031/BusinessLite/actions/runs/49762508377), 44 captures. Normal, compact and narrow variants reviewed separately. No web mockups. POS evidence is practice mode, not a posted sale.

| Screen/state | What the Windows capture shows | Change and regression gate |
| --- | --- | --- |
| Initial commissioning | Oversized brand panel; at narrow width the password confirmation/action needs scrolling. | Give the form a stable width; preserve all four fields, focus order and no default credentials. Keep long forms scrollable. |
| Developer login | Wide empty side panel and narrow inputs. | Apply the stable login width without changing developer entry, focus or denial handling. |
| New business | On compact, business and owner cards correctly stack, but the footer separates the two related sections. | Tighten section hierarchy and label the owner step clearly. Keep existing owner and new owner paths and sticky Create. |
| Businesses and modules | Dense undifferentiated checkboxes; confirmation card disappears below the fold. | Group module families, preserve dependency hints and order of authorization. Keep defaults and saved module flags identical. |
| Licence | Device identity looks like an editable control and renewal status reads as raw internal text. | Distinct read-only field and plain status with expiry; retain offline request/export, activation, failure messages and authorization. |
| Shop login | Brand takes nearly half of narrow client width; actual inputs are squeezed even on wide screens. | Make form width follow available host space; larger heading, spacing and 44-DIP fields. Verify Hindi/English and sign-in remains within view at 680×500. |
| Choose shop | Small picker visually disconnected from Open shop at bottom. | Widen picker; retained keyboard selection, sticky action and authorized shop list. Revisit action placement separately. |
| Owner home | Shop metadata and setup warning take priority over daily work. | Put New bill and common open actions first without enabling restricted actions; preserve shop/location name and setup warning. |
| Product register | Toolbar wraps; price/SKU/barcode compete with product name; compact table has little height. | Separate search and management, prioritize product/unit/price; preserve access to SKU/barcode, keyboard and sticky actions. |
| New product | Optional data and error compete with named sections; one-column form remains long at narrow size. | Prioritize name/unit/price, keep optional sections and inline validation. Preserve unit history and all entered values on resize. |
| Edit selling price | One field sits above a large dead area; Save and Cancel use equal emphasis. | Keep concise inline context and differentiated primary/secondary actions. Preserve exact price, Enter and Cancel. |
| Product saved | Success is easily missed under buttons; minimal distinction from regular helper text. | Style localized inline acknowledgement, no extra popup. |
| Product save error | Red OK competes with the failure message; acknowledgement itself is not destructive. | Use neutral acknowledgement and precise error copy without clearing the form. |
| Processing | Overlay is clear but disabled navigation looks like pale blank tiles. | Preserve readable background navigation while safely blocking other actions. |
| Loading products | Center card covers results, appropriate for real wait; avoid overlay for instant operations. | Keep progress accessible and retain search and table context. |
| Developer overview | Four equally weighted cards and readiness buried below the fold. | Promote blocking readiness, make status scan-friendly and keep refresh/failure behavior. |
| POS cards (wide and compact) | Photos/placeholder, star, item name and unit options fight for attention; latest compact screenshot shows three cart rows with Pay visible. | Differentiate item price, add, favorite and unit choice. Keep catalogue and cart height, barcode routing and payment shortcut. |
| POS list (wide and compact) | Table and large outlined per-row controls look utilitarian. | Use disciplined spacing and accessible emphasis without hiding list actions, cart amounts or switch-to-cards. |

**Visual evidence still needed:** POS payment/quantity dialogs; category, photo, unit and party masters; purchase, inventory, cash drawer; invoice history, detail, credit, exchange; reports, backup/restore and database studio. Source screens are not counted as visually accepted. Capture from a disposable native Windows shop before styling each of these; use synthetic data and never mark them passed on source alone.

**First implementation batch:** commissioning/developer login/shop login and authorized shop chooser share the width fix. No global theme, role, recording, licence, SQL or payment policy changes. Smaller side branding applies only outside workspaces. Existing credential controls and keyboard actions remain in place. Use new native geometry assertions plus the same normal/compact/narrow visual artifacts for comparison.
