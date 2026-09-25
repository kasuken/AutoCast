# AutoCast brand assets

The original source remains at `../LogoRAW`. It is an extensionless 2172 x 724
PNG with a white background and must not be overwritten.

## Logo files

- `autocast-logo-transparent.png` - full-canvas transparent master.
- `autocast-logo-horizontal.png` - tightly cropped primary logo for light surfaces.
- `autocast-logo-horizontal-on-dark.png` - transparent variant with the dark
  `Auto` word rendered white for dark surfaces.
- `autocast-mark-1024.png` - standalone play/broadcast symbol on a transparent
  square canvas.

## Application icons

The `icons` folder contains 512 px and 192 px PWA icons, a 180 px Apple touch
icon, 16/32/48 px favicon PNGs, and a multi-size `favicon.ico`. All use the
existing AutoCast symbol and retain transparency.

Run `../generate-brand-assets.ps1` after replacing the transparent master to
regenerate every derivative without modifying `LogoRAW`.
