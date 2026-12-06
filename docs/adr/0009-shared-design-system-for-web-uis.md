# 0009. Shared design system for the web UIs: design tokens and framework-agnostic CSS components

- **Status:** Proposed
- **Date:** 2026-12-06
- **Related:** [0003](0003-web-client-authentication-via-bff.md) (the web client signs in through the SSO's pages), [0004](0004-local-development-environment.md) (generated output is committed and never edited by hand), [0006](0006-user-registration-and-login-flow.md) (registration and login pages in the SSO)

## Context

ChattyDuck has two web UIs, built with different technologies:

| UI | Layer | Technology | What users see there |
|---|---|---|---|
| Web client | Client | React + TypeScript, built by Vite, runs in the browser | The chat app itself |
| SSO pages | Core (hosted by the SSO) | ASP.NET Core Razor Pages, rendered on the server | Registration, login, logout, consent, errors (ADR 0006) |

A user moves between them on every sign-in: the web client sends them to the SSO's login page and back (ADR 0003). To feel like one product, both have to follow the same brand, defined in the brand book in `docs/design/`: colour scales with light and dark semantic roles, typefaces and a type scale, spacing, corner radius, and the message bubble. Without something shared, each UI would copy those values and rebuild the same controls in its own stack, and the two would drift apart.

### What has to be shared

- **Design tokens:** colours per theme, typefaces, type styles, spacing, radius. These are the same in every UI.
- **Component look and states:** what a button, a form field, a card or an alert looks like, including hover, focus, disabled and error. If each UI writes these separately, they drift apart.
- **Fonts:** Inter and Montserrat, self-hosted. The SSO pages keep a strict Content Security Policy (`default-src 'self'`), which blocks fonts from other origins.

### Constraints

- **Technology neutrality (CLAUDE.md).** Whatever is shared must work in both stacks and in any future one, without coupling them through .NET assemblies or JavaScript framework code. HTML and CSS are the shared ground: both UIs produce them in the end.
- **The SSO pages must work without JavaScript.** Login and registration are plain HTML forms that post to the server. Shared styling must not depend on client-side code to render or to submit forms. Password managers must still recognise the fields.
- **No runtime coupling.** The SSO must not load styles from the web client's origin or any other service at runtime. Each UI serves the design system from its own origin.
- **Deployability (CLAUDE.md, ADR 0004).** Each UI must still build and run in every target (Aspire, compose, later Kubernetes) on its own, with the same build steps everywhere.
- **Mobile is planned.** A future native mobile client can't use CSS, but it should be able to use the same token values.

## Decision

### 1. One design system package with two levels: tokens, then CSS components

We will create one design system package in the Client layer, at `src/clients/design-system`, next to the shared client assets. It contains no JavaScript framework code, only:

1. **Design tokens:** the single source of every token value.
2. **A CSS component library:** framework-agnostic CSS classes built on the tokens.
3. **Fonts:** the self-hosted Inter and Montserrat files with their licences (SIL Open Font License 1.1).

The token values live only in this package, in the repository, so builds can read them and changes to them are reviewed like code. The brand book in `docs/design/` explains why the tokens are what they are and refers to the package for the values instead of repeating them.

### 2. Level 1: tokens in the W3C design-token format, generated into CSS custom properties

- Tokens are written as JSON in the **W3C Design Tokens Community Group (DTCG) format** (`$value`, `$type`). It is a vendor-neutral format, and several tools can read and write it.
- They are kept in two tiers, as the brand book describes:
  - **Scale tokens:** `blue-50` … `blue-950`, `space-*`, `radius-*`, font families and type sizes. These are the raw material.
  - **Semantic tokens:** `surface`, `text`, `primary`, `bubble-own` and so on. Each one refers to a scale token, with a different reference for each theme (light, dark). Components use only semantic tokens.
- **Style Dictionary** generates the CSS from the token files. The generated CSS has:
  - one custom property per token, prefixed `--cd-` (for example `--cd-primary`, `--cd-space-3`, `--cd-radius-full`). Characters that aren't valid in a custom property name become hyphens (`space-0.5` → `--cd-space-0-5`);
  - the **light theme as the default**, the **dark theme under `prefers-color-scheme: dark`**, and an override with a `data-theme="light"` or `data-theme="dark"` attribute on the root element, so a UI can offer a theme switch.
- The same token files can later produce output for other platforms (for example Swift or Kotlin constants for the mobile client) without changing the source.

### 3. Level 2: CSS components with a markup contract

- Components are **plain CSS classes**, prefixed `cd-` and named in BEM style (`cd-button`, `cd-button--primary`, `cd-field__error`). The prefix keeps them apart from any other CSS in an app.
- **The component's API is its HTML:** the elements, classes and attributes it expects. Each component is documented with an HTML example of that markup. Changing the markup a component expects is a breaking change.
- **State is expressed with standard HTML and ARIA attributes, not with framework class names.** A field in error is `aria-invalid="true"`, a disabled button is `disabled`, an error text is referred to by `aria-describedby`. This way the styling works the same in both stacks, and the states are accessible by default. Each stack produces these attributes its own way (Razor tag helpers in the SSO, React props in the web client).
- **Plain modern CSS, no preprocessor.** Custom properties, native nesting and cascade layers cover what Sass or Less would be used for, and neither UI needs another compiler.
- **The library's CSS sits in cascade layers** (`cd.reset`, `cd.base`, `cd.components`). An app's own CSS, written outside these layers, always wins over the library without specificity tricks.
- **What goes into the package:** anything defined by the brand book (buttons, form fields, checkbox, card, alert, link, the brand header with the logo, the message bubble, the badge). **What stays in each app:** page layout and components that only make sense in that app.
- **The first components are the ones the SSO pages need:** button, form field (label, input, help text, error), checkbox, card (including the sign-in card), alert, link and the brand header.

### 4. Each UI uses the classes in its own idiomatic way

- **SSO (Razor Pages):** writes the markup with the `cd-` classes directly. Partials or tag helpers can hide repeated markup (for example a form field with its label and error) without changing the HTML they produce.
- **Web client (React):** wraps the classes in thin React components (`<Button variant="primary">` renders `<button class="cd-button cd-button--primary">`). The wrappers live in the web client, not in the package, so the package stays free of React.
- The markup for a component is therefore written once per stack. That is the cost of sharing without a shared runtime (see Alternatives considered). Each component is a few lines of markup, and the look and states are written only once.

### 5. Build and delivery: the built CSS is committed, and each UI serves it from its own origin

- The package has a build step (Node.js, Style Dictionary) that produces the files the UIs use: a tokens stylesheet, a components stylesheet that includes it, and the fonts.
- **The build output is committed**, like the compose and Helm output in ADR 0004. CI rebuilds it and fails if the result differs from the committed files. The same rule applies: the output is never edited by hand. Committing it means the SSO's .NET build and its container image don't need Node.js.
- **The web client** uses the package as a local package dependency in its Node.js build, not through a public registry.
- **The SSO** copies the built files into its static web assets at build time and serves them from its own origin, under a version-free path of its own. Its Content Security Policy doesn't need to allow any other origin.
- **Neither UI loads the design system from another origin at runtime.**

### 6. No other CSS framework next to the design system

Neither UI combines the design system with a general-purpose CSS framework such as Bootstrap. Two sets of base styles would fight each other, and every component would need overrides to look like the brand. The SSO has only a few pages, so building them on the design system alone is a small job.

## Alternatives considered

- **Tokens only (level 1), with each UI writing its own components.** Cheaper to start. Not chosen: colours and spacing would match, but buttons, fields and their focus, error and disabled states would be written twice and drift apart. The sign-in pages are exactly where the two UIs meet, so that is where drift would be noticed first.
- **Sass or Less for the shared styles.** Not chosen: everything they would be used for here (variables, nesting, splitting files) is now plain CSS. A preprocessor would add a compiler to both builds, and Sass variables are compiled away, so they can't switch themes at runtime. CSS custom properties can.
- **Web Components (custom elements) for shared components**, which would share behaviour as well as looks. Not chosen as the base of the design system: form controls inside Shadow DOM don't take part in a plain HTML form post unless they implement form-associated custom elements, password managers recognise them unreliably, and the elements render nothing until their script loads. All of these hurt most on login and registration pages. Custom elements may still be considered later for decorative pieces with no form role, with their own decision.
- **Rendering the SSO's login and registration pages with React.** One component stack for everything. Not chosen: credential handling would move into the browser app, the SSO would need extra API endpoints for login and registration, and the pages would depend on JavaScript. That works against the server-rendered flow in ADR 0006 and the BFF model in ADR 0003.
- **A CSS framework (Bootstrap, Tailwind) themed with the brand tokens.** Not chosen: Bootstrap's look and markup would still need overriding everywhere to match the brand. Tailwind's utility classes live in the markup, so the "component" would be a long class list copied between Razor and React, which is the drift this ADR tries to avoid. Either one also adds a third-party API that both UIs depend on.
- **Generating the CSS during every build instead of committing it.** No generated files in the repository. Not chosen: every .NET build of the SSO, its container image and the backend CI would then need Node.js. Committing the output keeps the SSO's build unchanged, and the CI check keeps the output honest, as with the deployment output in ADR 0004.
- **Serving the design system from one place at runtime** (a CDN or a static-asset service that both UIs link to). Not chosen: it is runtime coupling between services, it needs a change to the SSO's Content Security Policy, and both UIs would break if it is unavailable. It only pays off at a scale ChattyDuck doesn't have.
- **Keeping the token values outside the repository** (for example in a design tool or a published design document). Not chosen: a build can't read them, so the code would hold copies that nothing keeps in step with the source.

## Consequences

- **One look across the sign-in journey.** A user who goes from the web client to the SSO's login page and back sees the same brand, type and controls, in the same theme.
- **The SSO also gets light and dark themes**, following the user's system setting, with no extra work in the SSO.
- **Token values live in the repository.** Changing a colour or a spacing step is a change to the token files followed by a rebuild, reviewed like code. Design documents outside the package describe the values but never become a second source of them.
- **Markup is written twice, styles once.** Each new component means CSS in the package, plus markup in Razor (when the SSO needs it) and a thin wrapper in React. The HTML example for each component is what keeps the two in step, so it must stay accurate.
- **The markup contract can break both UIs at once.** Renaming a class or changing a component's expected structure affects the SSO and the web client in the same change, which is also when it has to be fixed in both.
- **A Core service now uses a Client-layer package at build time.** It is a static asset, like an image, not a runtime dependency, and it doesn't change the inward flow of runtime calls. The SSO's pages are the one place where a Core service shows UI to users, and this is the cost of keeping that UI on-brand.
- **Node.js becomes part of CI for the design system**, to build the package and check the committed output. The SSO's own build and image stay free of it.
- **UI taken from third-party templates or samples has to be adapted before use** (for example an identity server's sample login pages). Anything in it that relies on another CSS framework or its JavaScript (for example a dropdown menu) needs a replacement built on the design system, or is dropped if ChattyDuck doesn't need it.
- **Accessibility is designed in once.** Focus rings, contrast and state attributes are fixed in the package. Both UIs still need to produce the right ARIA attributes in their markup for it to work.
- **No deployment target changes.** No new service, Aspire resource, compose service or configuration key is added. The SSO's container image build needs the package's committed output in its build context.

### Follow-up work

- [ ] Create the package at `src/clients/design-system`: token files in DTCG format (scale and semantic tiers, light and dark), the Style Dictionary build, the fonts with their licences, and a README with the conventions in Decisions 2 and 3.
- [ ] The token values and font files exist only in the package, and `docs/design/README.md` refers to the package for them.
- [ ] First components with an HTML example each: button, form field, checkbox, card and sign-in card, alert, link, brand header.
- [ ] CI: build the design system and fail when the committed output differs from a fresh build.
- [ ] Web client: depends on the package, its styles are built on the design system, and it has thin React wrappers for the first components.
- [ ] SSO: serves the built files from its own origin; its layout and account pages (registration, login, logout, consent, errors) are built on the design system alone, with no other CSS framework, carry Chatty Duck branding, and give state through ARIA attributes.
- [ ] SSO container image: include the design system's built output in the build context.
- [ ] Update the project structure table in CLAUDE.md with the new package.
- [ ] Later: chat-specific components (message bubble, badge, composer) when the web client's chat screen is built.
