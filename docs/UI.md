# UI Guidelines

## 1. Responsive Design

- The UI must be responsive and accessible across all device sizes (mobile, tablet, desktop)
- Use responsive breakpoints to ensure optimal layout and readability on all screen sizes
- Test layouts at: 320px (mobile), 768px (tablet), 1024px (desktop), and 1920px (wide screens)
- Ensure touch targets are at least 44px × 44px for mobile usability
- Prioritize mobile-first approach in CSS and layout decisions

## 2. Light & Dark Mode

- Implement a dual color palette supporting both light and dark themes
- Maintain sufficient contrast ratios (WCAG AA compliance minimum)
- **Light Mode:**
  - Background: Light neutral (e.g., #FFFFFF or #F5F5F5)
  - Text: Dark neutral (e.g., #1A1A1A)
  - Accents: Define primary, secondary colors
  
- **Dark Mode:**
  - Background: Dark neutral (e.g., #1A1A1A or #121212)
  - Text: Light neutral (e.g., #FFFFFF or #F5F5F5)
  - Accents: Same hues with adjusted saturation/brightness

- Store theme preference in localStorage
- Allow users to toggle between themes easily

## 3. Coherent Design System

### Color Palette

- Define a consistent color palette across light and dark modes
- Use semantic colors: primary, secondary, success, warning, error, info
- Limit color usage to avoid visual clutter

### The organization's accent

Each organization picks an accent color in Settings → Branding. The API accepts it only when white or near-black (`#0f172a`) text on it reaches 4.5:1.
The shell computes its other colors from it (`web/src/lib/accent-palette.ts`) and sets them on its root (`.tenant-accent` in `web/src/styles.css`):

| Use | Color | Class |
| --- | --- | --- |
| Fill: primary buttons, the SideBar's mark | The accent, as it is, in both themes | `bg-accent` |
| Text on the accent | White or near-black, whichever contrasts more | `text-on-accent` |
| Text, icons and focus rings in the accent's color | The accent, darkened (light theme) or lightened (dark theme) until it reaches 4.5:1 on the theme's surfaces and its tint | `text-accent-text`, `outline-accent-text` |
| Tint: the current page's link, the avatar | The surface with 8 % of the accent (light theme) or 20 % (dark theme) | `bg-accent-light` |

- Never use the accent itself as text or as an outline: a light accent doesn't reach 4.5:1 for text or 3:1 for a focus ring (WCAG 2.2, 1.4.11).
- Before sign-in there is no organization: the landing page uses SGC's own colors, the `brand-*` tokens.
- An accent the shell can't read keeps the default colors of `styles.css`.

### Typography

- Choose 1-2 primary font families for consistency
- Define clear type hierarchy with font sizes: heading (H1-H6), body, caption
- Maintain consistent line-height and letter-spacing
- Use font weights strategically (regular, medium, bold)

### Icons

- Use a single icon library/style throughout the application
- Maintain consistent sizing (e.g., 16px, 24px, 32px)
- Ensure icons are clearly recognizable and intuitive
- Use consistent stroke width and visual weight

## 4. Performance Budget

Some users are on slow or mobile connections, so the first visit stays small (the project owner's decision, 2026-12-07; numbers set 2026-12-10).

| Each page | Limit (gzip) | Measured 2027-01-01 |
| --- | --- | --- |
| JavaScript | 150 KB | 112 KB (landing), 129 KB (dashboard), 136 KB (roles), 145 KB (a user), 145 KB (users), 148 KB (a role), 148 KB (organization), 149 KB (audit log), 149.7 KB (import) |
| CSS | 20 KB | 8 KB |

- **What counts:** everything a first visit to the page loads: the entry file, the chunks of the page's routes, and everything they import, each file once.
  Chunks loaded later (another route, a lazy import) don't count.
- **Units:** KB of 1,024 bytes, gzip at its highest level. Vite's build output shows kB of 1,000 bytes at a lower level, so its numbers read higher.
- **Check:** `npm run build`, then `npm run size` (`web/scripts/check-size.mjs`). It fails above a limit and lists the page's files, largest first.
  A new page goes into the script's `pages`: it fails for one that isn't there. Phase 0's settings (160 KB) are over the limit, which didn't cover them then:
  the script lists them apart, and no new page joins them.
- **A form loads when its dialog opens** (the project owner's decision, 2026-12-27): TanStack Form and zod weigh 33 KB.
  A page near its limit also loads on demand its confirmations, and the parts that only some users see.
- **A page loads only the messages it shows.** Each message goes into the files that name it (`m.<key>`), so a new page's texts don't slow down the others.
  `npm run size` also fails when the landing page loads a message that isn't its own (`landingMessages` in the script), whatever its size.
- **The API's error messages load after the page,** once the shell shows, or with the first error if it comes before: `api/server-error-messages.ts`, 9 KB,
  which grows with the API's codes. `npm run size` fails if a page loads them itself.
- **Heavy libraries load only on the routes that use them,** never in the shell: the TipTap editor, the xyflow canvas.
  Each route is its own chunk already (`autoCodeSplitting` in `vite.config.ts`).
- **Raising a limit** is a change to this table and to `check-size.mjs` together, with the reason in the pull request.

## Additional Notes

- To be expanded with additional rules as needed
