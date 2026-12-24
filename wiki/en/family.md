---
title: Family, profiles and friends
short: Family & friends
description: Share your Jellyfin with the people you live with and your friends: one password for the home, a profile each, invite links.
platforms: Windows, Mac, iPhone
---

Mira gives three ways to share your Jellyfin, from the closest to the furthest. All of them start in **Settings**, from the Jellyfin administrator's account, and need Mira's extension on your Jellyfin (see [Set up Jellyfin](jellyfin.md#get-the-server-ready)).

## The home: one password, a profile each

For the people who live with you.

1. **Settings → Family & friends → Family → Turn on the home**, and choose the home's password.
2. Add each person: each one is a **profile**, a Jellyfin account of its own (with its own progress and favourites), with an optional 4-digit PIN.
3. On a new device, Mira asks for the home's password once, then shows **Who’s watching?**: each person taps their profile. After that, Mira opens straight on the last profile used on that device.

```figure hall
“Who's watching?”: the home's four profiles, each with its picture.
1. A profile | One click, a PIN if they set one
2. **I have my own account** | For a guest who has one on your Jellyfin
3. **Leave this home** | This device asks for the password again
4. **Ask every time Mira opens** | For a device everyone shares
```

To bring a device in from anywhere without typing an address, **Add a device** makes a home link. It works once and ends after 48 hours.

The home's devices are listed in the same place, each with **Remove**.

### Can download

A profile with **Can download** gets every download option (missing episodes, **Follow…**, **Find a better version**, see [Downloads](downloads.md)) and may keep subtitles on Jellyfin, without administering Jellyfin.

### An administrator in the home

An administrator can be a profile too, but only with a PIN, so that the home's password alone never opens your server. Five wrong PINs lock a profile for 5 minutes, an administrator's for an hour.

> [!TIP]
> Switch profile from your picture at the bottom of the left bar, or with <kbd>Ctrl</kbd> + <kbd>P</kbd> (<kbd>⌘</kbd> + <kbd>P</kbd> on the Mac). On the iPhone, touch and hold the Settings tab.

### A device everyone shares

On a device several people use, such as the living-room PC, turn on **Ask every time Mira opens** at the bottom of **Who’s watching?**: Mira then shows the profiles at every opening instead of going straight to the last one. It's set for that device only, and off at first.

## Friends

**Settings → Family & friends → Friends**:

- **Invite a friend…** gives a friend an account of their own that sees only the libraries you choose, then, once **Away from home** is set up, makes a short link to send them (`miracinema.app/join#…`).
- Your friend opens it on a device with Mira: no address, no password, no Tailscale account. Their device then waits until you **Let in** (or **Refuse**) it in Mira. The link works once and ends after 48 hours.

From outside your home, friends and home devices go through Tailscale: set up **Away from home** once with its guide (see [Away from home](away.md)).

## Party guests

**Your party** is a link that stays the same: whoever opens it lands in your watch together group, even without an account. See [Watch together](together.md#your-party-link).

> [!PRIVACY]
> Each profile and each friend is an ordinary Jellyfin account on your server. Nothing goes through a Mira server: there is none. The join link carries what the device needs after the `#`, which browsers never send to miracinema.app.
