/* @hatch/ui - the shared vocabulary and components for Hatch's web apps.
   The tokens are a separate entry point (`@hatch/ui/tokens.css`) because a
   stylesheet is imported by the app's own stylesheet, not by its JavaScript.

   A component's own styles are NOT a separate entry point: each component
   imports its colocated .css itself, so adding a component to an app is one
   import rather than two.

   The cost of that, knowingly: a CSS import is a side effect, so a barrel
   export puts every component's styles in every consuming app's bundle even
   where the component is tree-shaken out of the JavaScript. Both consumers now
   render the whole library - the top bar brought the theme switch with it -
   so per-component entry points would buy nothing and cost every import site
   an extra specifier. Revisit if a consumer ever wants a genuinely small slice
   of the library. */
export { ThemeProvider } from './theme/ThemeProvider';
export { useTheme } from './theme/useTheme';
export {
  applyChoice,
  applyPalette,
  readPalette,
  writePalette,
  themeColorFor,
  applyThemeColor,
  refreshThemeColor,
} from './theme/themeStore';
export {
  LAST_PALETTE_STORAGE_KEY,
  checkSeed,
  readLastSeed,
  rollSeed,
  storePalette,
  type SeedCheck,
} from './theme/randomPalette';
export { paletteCss } from './theme/palette/sheet';
export * from './theme/holiday';
export { SEED_PARAM, applySharedSeed, seedFromHref, shareLink } from './theme/sharedSeed';
export type { ThemeChoice, ResolvedTheme, ThemeContextValue } from './theme/themeContext';
export { HolidaysLine, ThemeSwitch } from './components/ThemeSwitch';
export type { ThemeSwitchTone } from './components/ThemeSwitch';
export { PaletteBoard } from './components/PaletteBoard';
export type { PaletteBoardProps } from './components/PaletteBoard';
export { PaletteConfigurator } from './components/PaletteConfigurator';
export type { PaletteConfiguratorProps } from './components/PaletteConfigurator';
export { ParameterControls } from './components/ParameterControls';
export type { ParameterControlsProps } from './components/ParameterControls';
export { HueDial, RIM_TOKENS } from './components/HueDial';
export type { HueDialProps } from './components/HueDial';
export { ParameterSlider } from './components/ParameterSlider';
export type { ParameterSliderProps } from './components/ParameterSlider';
export { TopBar } from './components/TopBar';
export type { TopBarProps } from './components/TopBar';
export { HatchMark } from './components/HatchMark';
export type { HatchMarkProps } from './components/HatchMark';
export { ColumnMark } from './components/ColumnMark';
export type { ColumnMarkProps } from './components/ColumnMark';
export { AssistantMark } from './components/AssistantMark';
export type { AssistantMarkProps } from './components/AssistantMark';
export { ASSISTANT_MARK_VIEWBOX, ASSISTANT_MARK_SHARDS, ASSISTANT_MARK_SPARK } from './brand/assistantMark';
export {
  HATCH_MARK_VIEWBOX,
  HATCH_MARK_CAP,
  HATCH_MARK_BODY,
  HATCH_MARK_GRADIENT,
  HATCH_ICON_GRADIENT,
  HATCH_MARK_BOUNDS,
  hatchMarkSvg,
  hatchIconSvg,
} from './brand/hatchMark';
export type { HatchMarkSvgOptions, HatchIconSvgOptions } from './brand/hatchMark';
export { Menu, MenuCaret, useMenuOpen } from './components/Menu';
export type { MenuProps, MenuItemProps, MenuBarProps, MenuTriggerProps, MenuTone, MenuAlign } from './components/Menu';

/* The primitives. Ordered the way a page is built rather than alphabetically:
   the frame first, then what goes in it, then what it says. */
export { PageHeader } from './components/PageHeader';
export type { PageHeaderProps, PageHeaderLevel } from './components/PageHeader';
export { useCopyAnnounce } from './components/useCopyAnnounce';
export { SegmentedControl } from './components/SegmentedControl';
export type { SegmentedControlProps, SegmentedOption } from './components/SegmentedControl';
export { Card } from './components/Card';
export type { CardProps } from './components/Card';
export { Grid } from './components/Grid';
export type { GridProps, GridCols } from './components/Grid';
export { Table } from './components/Table';
export type { TableProps } from './components/Table';
export { Modal, ModalRow } from './components/Modal';
export type { ModalProps, ModalRowProps, ModalWidth, ModalTone } from './components/Modal';
export { Callout, useCallout } from './components/Callout';
export type { CalloutProps, CalloutGroupProps, UseCallout } from './components/Callout';
export { Field } from './components/Field';
export type { FieldProps } from './components/Field';
export { Button } from './components/Button';
export type { ButtonProps, ButtonVariant } from './components/Button';
export { Badge } from './components/Badge';
export type { BadgeProps, BadgeTone } from './components/Badge';
export { Text } from './components/Text';
export type { TextProps, TextTone } from './components/Text';
export { EmptyState } from './components/EmptyState';
export type { EmptyStateProps } from './components/EmptyState';
export { ProjectMark, markVars } from './components/ProjectMark';
export type { ProjectMarkProps, ProjectMarkSize } from './components/ProjectMark';

/* The colour arithmetic a status column and a project's own mark both need:
   is this a colour at all, and which ink reads on it. */
export { isHexColor, safeColor, channels, luminance, contrastInk, INK_ON_LIGHT, INK_ON_DARK } from './color';

/* The closed set of stock icons a project may draw instead of its letters. */
export { PROJECT_ICONS, PROJECT_ICONS_BY_SLUG } from './icons';
export type { ProjectIcon } from './icons';
export { LockIcon } from './icons/LockIcon';
