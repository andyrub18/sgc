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

| Each page of the shell (landing, dashboard) | Limit (gzip) | Measured 2026-12-10 |
| --- | --- | --- |
| JavaScript | 150 KB | 107 KB (landing), 112 KB (dashboard) |
| CSS | 20 KB | 6 KB |

- **What counts:** everything a first visit to the page loads: the entry file, the chunks of the page's routes, and everything they import, each file once.
  Chunks loaded later (another route, a lazy import) don't count.
- **Units:** KB of 1,024 bytes, gzip at its highest level. Vite's build output shows kB of 1,000 bytes at a lower level, so its numbers read higher.
- **Check:** `npm run build`, then `npm run size` (`web/scripts/check-size.mjs`). It fails above a limit and lists the page's files, largest first.
  A new shell page goes into the script's `pages`.
- **Heavy libraries load only on the routes that use them,** never in the shell: the TipTap editor, the xyflow canvas.
  Each route is its own chunk already (`autoCodeSplitting` in `vite.config.ts`).
- **Raising a limit** is a change to this table and to `check-size.mjs` together, with the reason in the pull request.

## Additional Notes

- To be expanded with additional rules as needed
