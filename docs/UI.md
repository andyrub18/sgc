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

## Additional Notes

- To be expanded with additional rules as needed
