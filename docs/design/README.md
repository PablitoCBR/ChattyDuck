# Chatty Duck

The design system for **Chatty Duck**, a real-time chat app built as a learning project. Tagline: *Your friendly connection.*

The brand comes from one place: the logo, a yellow rubber duck chatting inside a sky-blue speech bubble, with the wordmark set in two blues. The UI should feel the same way the logo does: bright, rounded and friendly. It should also stay calm enough to read conversations in all day.

> This folder holds the **visual** design records for Chatty Duck: images, mockups and specimens. The design tokens themselves (exact values, per theme) live in the [Chatty Duck design system artifact](https://claude.ai/artifact/8THFNuxTTcnYRS8CzWGepz), not in the repository.
>
> | File | What |
> | --- | --- |
> | `README.md` | This brand book |
> | [`color-palette.svg`](color-palette.svg) | Colour scales, semantic roles for light and dark, and a chat screen using them |
> | [`typography.png`](typography.png) | Typefaces, the type scale with samples, and a chat thread set in it |
> | [`spacing-and-radius.png`](spacing-and-radius.png) | Spacing scale, corner radii, the message bubble measured, controls and nested corners |
> | [`shadows.png`](shadows.png) | The four shadow levels in light and dark, a menu, toast and dialog using them, do and don't |
> | [`icons.png`](icons.png) | The Lucide icon inventory, the two sizes, colour use, read receipts, do and don't |
> | [`components.png`](components.png) | The components put together as the chat screen (light and dark), and the parts on their own |
> | [`sign-in-card.png`](sign-in-card.png) | The sign-in card on the page (light and dark), its states, on a phone, and its measurements |
> | [`registration-card.png`](registration-card.png) | The registration card on the page (light and dark), its states, on a phone, and its measurements |

> **Status:** the foundations (colour, typography, spacing and corner radius, shadows, iconography, logo) and fifteen components, including the sign-in and registration cards, are in place.

## Colour

![Chatty Duck colour palette: seven scales, light and dark roles, and a chat screen using them](color-palette.svg)

### Where the colours come from

Four colours are sampled straight from the logo. Each one anchors its own 11-step scale (50–950):

| Scale | Logo value | From the logo | Role in the UI |
| --- | --- | --- | --- |
| `blue` — Duck Blue | `blue-600` `#0072d2` | "Chatty" in the wordmark | Primary: actions, links, my own messages |
| `sky` — Sky | `sky-400` `#50b0e8` | "Duck" in the wordmark, bubble ring | Other people's messages, info, focus in dark |
| `yolk` — Duck Yellow | `yolk-300` `#f8c010` | The duck | Accent: mentions, highlights, mascot moments |
| `beak` — Beak Orange | `beak-500` `#f88008` | The beak | Attention: unread badges and counters |

Three supporting scales fill the gaps:

- **`slate`** is a neutral with a hint of blue, taken from the logo's navy outline (`#105888`). Every background, border and text grey comes from it, so the greys sit comfortably next to the blues.
- **`green`** and **`red`** are for success and error only. They are not brand colours, so they never appear as decoration.

The scales were made in OKLCH. Lightness falls evenly from 50 (almost white) to 950 (almost black), and the logo colour sits at its natural step. In practice, the same step number in two scales has a similar lightness, so `blue-600` and `red-600` both carry white text.

### Use semantic tokens, not scale steps

Components use the **semantic tokens** (`surface`, `text`, `primary`, `bubble-own`…). Each one points to a scale step and switches between the **Light** and **Dark** themes. Scale steps (`blue-600`) are raw material: use one directly only when no semantic token fits, and if that keeps happening, add a semantic token.

| Group | Tokens | Light → Dark |
| --- | --- | --- |
| Surfaces | `bg`, `surface`, `surface-raised`, `surface-sunken`, `surface-hover` | white and `slate-50` → `slate-950`…`slate-800` |
| Lines | `border` (hairlines), `border-strong` (controls, ≥3:1) | `slate-100` / `slate-400` → `slate-800` / `slate-500` |
| Text | `text`, `text-muted` | `slate-900` / `slate-600` → `slate-50` / `slate-300` |
| Brand | `primary`, `primary-hover`, `primary-subtle`, `on-primary`, `link`, `focus-ring` | `blue-600` → `blue-400` |
| Accent | `accent`, `on-accent`, `accent-subtle` | `yolk-300` in both themes |
| Attention | `attention`, `on-attention` | `beak-500` → `beak-400` |
| Messages | `bubble-own` + `on-bubble-own`, `bubble-other` + `on-bubble-other` | `blue-600` / `sky-100` → `blue-600` / `slate-800` |
| Status | `success`, `warning`, `danger`, `info`, each with a `-subtle` background; `danger-solid` + `on-danger-solid` for destructive buttons | 700/600 steps → 300 steps |

### Rules

- **Blue does the work, yellow adds the cheer.** `primary` marks things you can act on. `accent` (Duck Yellow) is for highlights only: a mention behind a message (`accent-subtle`), the mascot, an empty state. Never use it for body text or as the only signal of state; it is too light on white (1.7:1).
- **Message bubbles echo the logo.** My messages are `bubble-own` (Duck Blue, white text). Everyone else's are `bubble-other`: the logo's pale bubble blue (`sky-100`) in light, `slate-800` in dark. The two always differ in lightness, not just hue.
- **Orange means "look here".** `attention` is only for unread counts and new-activity badges. Badge text is `on-attention` (dark ink), never white, because white on orange fails contrast.
- **Pair every fill with its `on-` token.** `primary` → `on-primary`, `accent` → `on-accent`, `danger-solid` → `on-danger-solid`. On `primary-subtle`, use `primary-hover` for text.
- **Status needs more than colour.** `success` and `danger` differ in lightness as well as hue, but always pair them with an icon or label (for example, a "Failed to send" label beside a red icon).
- **Dark mode is not inverted light mode.** Surfaces get lighter as they rise (`bg` → `surface` → `surface-raised`), and brand colours move to lighter steps so they stay readable. `bubble-own` stays at `blue-600` in both themes so your own messages look the same everywhere.

### Contrast

Every text pairing above meets **WCAG AA (4.5:1)** in both themes, and `border-strong` and `focus-ring` meet **3:1** against their surfaces. Some checked ratios:

| Pair | Light | Dark |
| --- | --- | --- |
| `text` on `surface` | 15.7 | 15.0 |
| `text-muted` on `bg` | 6.3 | 7.7 |
| `on-primary` on `primary` | 4.8 | 6.9 |
| `on-bubble-other` on `bubble-other` | 12.2 | 11.8 |
| `on-attention` on `attention` | 7.2 | 8.8 |
| `on-accent` on `accent` | 11.2 | 11.2 |
| `border-strong` on `surface` | 3.4 | 3.2 |
| `focus-ring` on `surface` | 3.6 | 8.2 |

## Typography

![Chatty Duck typography: Montserrat, Inter and system monospace, the type scale, and a chat thread in light and dark](typography.png)

### Typefaces

| Family token | Typeface | Why | Used for |
| --- | --- | --- | --- |
| `display` | **Montserrat** (variable, 100–900) | The closest match to the logo wordmark: the same geometric, round letters. Headings set in it look like they belong next to the logo. | Display and title styles only |
| `sans` | **Inter** (400, 500, 600, 700) | Designed for screens: very legible at small sizes, compact, with tabular figures for times and counters. Montserrat is too wide for long chat threads. | Messages and all UI text |
| `mono` | The system's monospace font (Cascadia Code on Windows, SF Mono on macOS, then Consolas…) | No extra download, and developers already know it. | Code blocks and inline code |

Both typefaces are open source (SIL Open Font License 1.1); the font files and licences are kept in the design system artifact, not in this repository. The font files are subset to Latin and Latin Extended, so Polish and other European characters (ą, ę, ł, ż…) are covered.

### Type scale

Sizes are in px with line heights on a 4px grid, so text lines up with the spacing scale that comes next.

| Style | Family | Size / line | Weight | Use it for |
| --- | --- | --- | --- | --- |
| `display` | display | 40 / 48 | 700 | Sign-in hero, empty-state headline: once per screen |
| `title-1` | display | 28 / 36 | 700 | Page titles (Settings, Create account) |
| `title-2` | display | 22 / 28 | 700 | Section and dialog titles |
| `title-3` | display | 18 / 24 | 600 | Conversation header, card titles |
| `body-lg` | sans | 17 / 26 | 400 | Intro and onboarding paragraphs |
| `body` | sans | 15 / 22 | 400 | **Message text** and default UI text |
| `body-strong` | sans | 15 / 22 | 600 | Sender names, unread conversation names |
| `label` | sans | 14 / 20 | 500 | Buttons, form labels, tabs, menu items, list previews |
| `caption` | sans | 12 / 16 | 400 | Timestamps, read receipts, helper and error text |
| `overline` | sans | 11 / 16 | 600, uppercase, +0.66px tracking | Sidebar group labels, day separators |
| `counter` | sans | 11 / 14 | 700, tabular figures | Unread badge numbers |
| `code` | mono | 14 / 20 | 400 | Code in messages |

Below 640px wide, `display` drops to 32 / 40 and `title-1` to 24 / 32. Everything else keeps its size: message text never shrinks on mobile.

### Rules

- **Montserrat is the brand's voice, Inter does the reading.** Use `display` and the `title-*` styles for headings only. Never set messages, buttons or form text in Montserrat.
- **Messages are `body`.** 15px with a 22px line height keeps long threads readable. Cap a bubble at about 60 characters per line (roughly 440px).
- **Hierarchy comes from weight and colour before size.** In a message list, the sender is `body-strong` + `text`, the message is `body` + `text`, the time is `caption` + `text-muted`. Don't add new sizes to get emphasis.
- **Sentence case everywhere** ("Create account", not "Create Account"). The only uppercase text is `overline`.
- **Numbers that change use tabular figures** (`counter`, timestamps) so badges and times don't jump around as they update.
- **Minimum size is 12px** (`caption`), and 11px only for the uppercase `overline` and `counter`, which are short and bold enough to read.

## Spacing and corner radius

![Chatty Duck spacing scale, corner radii, the message bubble measured, controls and nested corners](spacing-and-radius.png)

### Spacing

Everything sits on a **4px grid**, the same grid the type line heights use, so text and boxes line up. The scale doubles its step as it grows: fine control where components are dense, big jumps where whole regions are separated.

| Token | Value | Typical use |
| --- | --- | --- |
| `space-0.5` | 2px | Between consecutive bubbles from the same sender |
| `space-1` | 4px | Icon to label in a chip, avatar to presence dot |
| `space-2` | 8px | Bubble vertical padding, gap between buttons, list-row vertical padding |
| `space-3` | 12px | Bubble horizontal padding, list-row horizontal padding, avatar to text |
| `space-4` | 16px | Gap between message groups, card padding, panel padding on mobile |
| `space-5` | 20px | Between stacked form fields |
| `space-6` | 24px | Panel and dialog padding on desktop, section title to content |
| `space-8` | 32px | Between sections of a page or dialog |
| `space-10` | 40px | Empty states and onboarding |
| `space-12` | 48px | Page margins on wide screens, hero padding |
| `space-16` | 64px | Between major regions of the sign-in and landing pages |

### Corner radius

Chatty Duck is round, like the speech bubble in its logo. Anything you press or type into is a **pill**. Containers get softer corners the bigger they are.

| Token | Value | Use it for |
| --- | --- | --- |
| `radius-xs` | 4px | Inline code, checkboxes, the inner corners of grouped message bubbles |
| `radius-sm` | 8px | Code blocks, image thumbnails in messages, tooltips |
| `radius-md` | 12px | Cards, menus, popovers, toasts, form fields, selected list rows |
| `radius-lg` | 16px | Panels (sidebar, message pane), dialogs, attachment previews |
| `radius-bubble` | 18px | Message bubbles |
| `radius-xl` | 24px | Mobile bottom sheets, the sign-in card |
| `radius-full` | 9999px | Buttons, the composer, avatars, badges, chips, toggles |

### The message bubble, measured

| Part | Token |
| --- | --- |
| Padding | `space-2` top and bottom, `space-3` left and right (with `body` text: 38px tall for one line) |
| Corners | `radius-bubble`. In a group, the corners on the sender's side that touch another bubble of the group drop to `radius-xs`, so the stack reads as one voice |
| Gap inside a group | `space-0.5` (same sender, within a few minutes) |
| Gap between groups | `space-4` (new sender or a pause) |
| Max width | About 60 characters (roughly 440px) or 75% of the pane, whichever is smaller |

### Rules

- **Only use steps from the scale.** If a design needs 10px or 14px, round to a neighbour. A gap that matters is worth a whole step.
- **Related things sit closer than unrelated things.** Bubbles in a group are 2px apart, groups are 16px apart, sections are 32px apart. Spacing does the grouping, so you rarely need dividers.
- **Pills for things you act on.** Buttons, the composer, chips and toggles use `radius-full`, so a person can tell at a glance what is interactive. Form fields on sign-in and settings are the one exception: they use `radius-md`, because a stack of pill-shaped fields reads as a stack of buttons.
- **Nested corners match.** Inner radius = outer radius − padding. A `radius-lg` (16px) panel with 8px padding holds `radius-sm` (8px) items. Never put a larger radius inside a smaller one.
- **Touch targets are at least 40px**, even when the visible control is smaller: pad the hit area, not the drawing.

## Shadows

![Chatty Duck shadows: four levels in light and dark, a message menu, toast and delete dialog, do and don't](shadows.png)

Chatty Duck is mostly flat: spacing and surface colours separate the panels, list rows and message bubbles. A shadow means one thing: **this is floating above the page**. The higher it floats, the larger and softer its shadow.

| Token | Level | Use it for |
| --- | --- | --- |
| `shadow-none` | On the page | Panels, list rows, message bubbles, the composer, cards inside panels |
| `shadow-sm` | Resting on the page | A card on its own on `bg`: the sign-in and registration cards, image and file previews in a message |
| `shadow-md` | Popping over content | Menus (message actions), popovers, the emoji picker, tooltips, toasts |
| `shadow-lg` | Blocking the page | Dialogs and mobile bottom sheets, over the `scrim` |

- **Each level comes with its surface.** `shadow-sm` sits on `surface` with a 1px `border`. `shadow-md` and `shadow-lg` sit on `surface-raised`, with `radius-md` for menus and popovers, `radius-lg` for dialogs and `radius-xl` for bottom sheets.
- **`scrim`** dims the page behind a dialog or bottom sheet (40% of `slate-950` in light, 60% black in dark). Nothing else uses it.
- **Dark mode lifts with colour as well as shadow.** On a dark page a shadow is hard to see, so the dark shadows are black and stronger, and the raised layer is lighter (`surface-raised` is `slate-800` on a `slate-950` page).
- **Light shadows are tinted** with `slate-900`, not pure black, so they look like the brand's blue-grey rather than dirt.
- **Never** put a shadow on a message bubble, a button or a text field, never use a coloured or glowing shadow, and never use a shadow to show focus: focus is the `focus-ring`.

## Iconography

![Chatty Duck icons: the 43-icon Lucide inventory, 16px and 24px sizes, colour use, read receipts, do and don't](icons.png)

### The icon set: Lucide

Chatty Duck uses **[Lucide](https://lucide.dev)**, an open-source icon set (ISC licence). Every icon is drawn on a 24px grid with a 2px stroke and round caps and joins: soft, friendly line work that matches the logo's rounded shapes and sits well next to Inter.

- **One drawing, two sizes.** Use the size tokens: `icon-md` (24px) by default, `icon-sm` (16px) next to small text. At 16px, set the stroke width to **2.25**, so lines render 1.5px instead of a thin 1.33px. The `Icon` component does this for you.
- **In code**, the web client gets the same icons from the `lucide-react` package (`<SendHorizontal size={24} />`), which strokes them with `currentColor`, so an icon takes its colour from the text around it. The names in the inventory below are Lucide's own, so each one maps straight to a package component (`send-horizontal` → `SendHorizontal`).
- **The SVG files** (the original 24px drawings) are kept in the design system artifact's **Icons** group, not in this repository. As files they show in black; the colour comes from the rules below.
- **Stroke only.** Lucide has no filled icons, so states are shown by shape and colour, not by filling an icon in.

### Inventory

43 icons cover the chat app today. Use the icon listed for a meaning, and add a new one here before using it, so one icon always means one thing.

| Area | Meaning and icon |
| --- | --- |
| Navigation | Chats `messages-square`, Contacts `users`, Notifications `bell`, Settings `settings`, Profile `user`, Search `search`, Sign out `log-out`, Back `arrow-left`, Menu `menu`, More actions `ellipsis`, Close `x`, New chat / add `plus` |
| Composer | Send `send-horizontal`, Attach `paperclip`, Emoji, react `smile`, Image `image`, File `file`, Mention `at-sign`, Code `code` |
| Message actions | Reply `reply`, Edit `pencil`, Copy `copy`, Delete `trash-2`, Pin `pin`, Copy link `link`, Download attachment `download` |
| Status | Sending `clock`, Sent `check`, Read `check-check`, Failed, warning `triangle-alert`, Info `info`, Success `circle-check`, Requirement not met yet `circle`, Error `octagon-alert`, Muted `bell-off` |
| Conversations & account | Group chat `hash`, Private, password `lock`, Message `message-square`, Show password `eye`, Hide password `eye-off`, Upload avatar `upload`, Light theme `sun`, Dark theme `moon` |

The online dot isn't an icon: `Avatar` draws it.

### Rules

- **Icons take the colour of their text.** Toolbar and composer icons are `text-muted`, and turn `text` on hover. The active item in navigation is `primary`. Icons inside a filled button use that button's `on-` token. Status icons use their status colour: `success`, `warning`, `danger`, `info`.
- **Read receipts are 16px, under your own bubbles:** `clock` while sending, `check` when sent (both `text-muted`), the double tick `check-check` in `primary` when read, and `triangle-alert` in `danger` if sending failed, followed by a "Failed to send" label. The single and double tick follow the convention people know from other chat apps.
- **Icon-only buttons are 40px square** (`icon-button`), pill-shaped (`radius-full`), with the 24px icon centred. Give each one an accessible label ("Send", "Attach file") and a tooltip.
- **An icon next to text matches its size:** 16px icons with `label` and `caption`, 24px with `body` and the titles. Keep `space-2` (8px) between a 24px icon and its label, `space-1` (4px) for a 16px icon.
- **Keep the stroke as drawn.** Don't change the stroke width to make an icon stand out (beyond the 16px adjustment above); use colour instead. Never mix in icons from another set.
- **Icons support words, they don't replace them** for anything that isn't universal. Send, search, close and back can stand alone; pin, mute or mention get a label or tooltip.
- **Decorative icons are hidden from screen readers** (`aria-hidden="true"`) when the text next to them already says the same thing.
- **The duck is not an icon.** The logo's duck is a brand mark; don't use it, or any other duck drawing, as a UI icon.

## Logo

Two files in the design system artifact's **Logos** group, both the real artwork. The original banner also lives in the repository at `src/clients/assets/chatty_duck_logo_banner.png`.

| File | What | Use it |
| --- | --- | --- |
| `chatty-duck-mark.png` | The duck in its speech bubble, background removed | Anywhere, on light or dark: the sign-in card (64px), the app header, favicons and app icons |
| `chatty-duck-logo-banner.png` | Mark, "ChattyDuck" wordmark and tagline, on a near-white background | Light backgrounds only: README headers, the landing page, documents |

- **Never redraw the logo**, recolour it, or set "ChattyDuck" in Montserrat as a stand-in for the wordmark. Use the files.
- **Keep clear space** around the mark of at least a quarter of its width, and don't show it smaller than 24px.
- **The banner has no dark version yet**, so in dark mode use the mark on its own with the name set as a heading.
- In running text and headings the product is written **Chatty Duck** (two words); the wordmark artwork spells it as one.

## Components

![Chatty Duck components: the chat screen built from them in light and dark, and the individual parts](components.png)

Fifteen React components cover the chat app's first screens: sign-in and registration, the conversation list, and a conversation. Each has its own guidelines and a live preview in both themes.

| Group | Component | What it is |
| --- | --- | --- |
| Actions | `Button` | Pill-shaped button: `primary`, `secondary`, `ghost`, `danger`; 40px or 32px |
| Actions | `IconButton` | 40px round button with one 24px icon, for toolbars, navigation and Send |
| Forms | `TextField` | Labelled field with helper or error text; password show/hide |
| Forms | `Composer` | The message box: attach, text, emoji, send |
| Forms | `Checkbox` | 20px checkbox with its label, such as "Keep me signed in" |
| Identity | `Avatar` | Picture or initials, 24/32/40px, with a presence dot |
| Identity | `Badge` | The orange unread counter |
| Messaging | `MessageBubble` | One message, with grouped corners, receipt and mention highlight |
| Messaging | `MessageGroup` | Consecutive messages from one sender |
| Messaging | `DaySeparator` | "Today", "Yesterday" between days |
| Navigation | `ConversationItem` | One row of the conversation list |
| Feedback | `Alert` | Inline info, success, warning or error message |
| Screens | `SignInCard` | The sign-in card: mark, greeting, email, password, keep me signed in, Sign in, create an account |
| Screens | `RegisterCard` | The registration card: email, first and last name, password with live rules, confirmation, Create account |
| Foundations | `Icon` | One Lucide icon from the inventory at 16px or 24px |

### How they fit together

- **A conversation** is a column of `MessageGroup`s, `space-4` apart, with a `DaySeparator` between days and the `Composer` pinned at the bottom. Start a new group when the sender changes or after a pause of a few minutes.
- **The conversation list** is a `surface` panel of `ConversationItem`s, stacked with no gap, under a header with a `title-3` heading and a small "New chat" `Button`.
- **Sign-in** is the `SignInCard`, centred on `bg` (see below). **Registration** is the `RegisterCard` (see below).
- **Problems are said in place**: an `Alert` above the composer when the connection drops, or at the top of a form when sign-in fails, never a pop-up.

### Using them in code

The components are plain React 18 + TypeScript, styled by one stylesheet that reads only token variables. The source (`components/src/index.tsx`), the stylesheet (`components/bundle.css`) and each component's guidelines live in the design system artifact, not in this repository. To use them, load `tokens.css` (the CSS variables for both themes), the fonts, then `bundle.css`; set `data-theme="light"` or `"dark"` on `<html>`. Class names start with `cd-`, so they won't clash with other styles.

## Sign-in card

![Chatty Duck sign-in card: on the page in light and dark, failed, locked-out and signing-in states, on a phone, and its measurements](sign-in-card.png)

The sign-in card is the SSO's login page (`/account/login`, ADR 0006). It's the `SignInCard` component in the design system, built only from tokens and `cd-` classes in `bundle.css`, so the SSO's Razor page can reproduce it by loading `tokens.css` and `bundle.css`, without React.

| Part | Design |
| --- | --- |
| Card | `surface`, 1px `border`, `shadow-sm`, `radius-xl` (24px), `space-8` (32px) padding, at most 400px wide, centred on `bg`. Sections `space-6` apart, fields `space-5` apart |
| Header | The duck mark at 64px, "Welcome back" in `title-1`, "Sign in to keep chatting." in `body`, `text-muted` |
| Fields | Email (`type="email"`, `autocomplete="username"`, focused on load) and Password (`autocomplete="current-password"`, show/hide toggle). Labels always visible |
| Keep me signed in | A `Checkbox`, mapped to the SSO's remember-login option; hidden when the SSO doesn't allow it |
| Action | One full-width `primary` button: "Sign in", and "Signing in…" with the form disabled while the request runs |
| Errors | A `danger` `Alert` above the fields, titled "Couldn't sign in": "Invalid email or password." (never say which one was wrong), or "Too many failed attempts. Try again in a few minutes." when the account is locked. The email is kept, the password cleared |
| Footer | "New to Chatty Duck? Create an account", in `link`, keeping the `returnUrl` |
| Phones | At 480px wide or less the card fills the screen: no border or rounding, `space-6` padding |

Compared with today's template page, the design drops the "Local Account" heading, the "External Account" column and the Cancel button (no external providers, per ADR 0006) and renames "Login" to "Sign in". There is no "Forgot password?" link until the SSO supports password reset.

## Registration card

![Chatty Duck registration card: on the page in light and dark, typing a password, email already registered and creating-account states, on a phone, and its measurements](registration-card.png)

The registration card is the SSO's registration page (`/account/register`, ADR 0006). It's the `RegisterCard` component, sharing the sign-in card's layout and classes, so the SSO's Razor page can reproduce it the same way.

| Part | Design |
| --- | --- |
| Card | Same as sign-in, but 440px wide so first and last name fit side by side |
| Header | The duck mark at 64px, "Create your account" in `title-1`, "You'll be signed in as soon as it's created." in `body`, `text-muted` |
| Fields | Email (`autocomplete="email"`, focused on load); First name and Last name side by side, `space-3` apart, with the hint "Your name is shown to the people you chat with."; Password (`new-password`); Confirm password. Maximum lengths match the SSO: 256, 100, 100, 128 |
| Password rules | Listed under the password from the start and ticked off as you type: at least 6 characters, an uppercase letter, a lowercase letter, a number, a symbol (ASP.NET Identity's defaults, which the SSO enforces). Each starts as an empty `circle` in `text-muted` and becomes a `circle-check` in `success`, so it changes shape as well as colour |
| Confirmation | "The passwords don't match." as soon as both are filled in and differ |
| Action | One full-width `primary` button: "Create account", and "Creating account…" with the form disabled. The person is signed in straight after, with no second login |
| Server errors | Shown under the field they belong to. For an email that already has an account, also a `danger` `Alert` with a "Sign in instead" link. Everything typed is kept except the passwords |
| Footer | "Already have an account? Sign in", keeping the `returnUrl` |
| Phones | At 480px or less the card fills the screen, and the names and the rules stack in one column |

Compared with today's template page, the design drops the "New Account" heading and the Cancel button, and puts the two name fields on one row. If the SSO's password options change, the listed rules change with them.
