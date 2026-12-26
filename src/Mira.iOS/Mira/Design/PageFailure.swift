import SwiftUI

/// A page Jellyfin did not give: said by what happened, « Jellyfin isn’t answering » only when it does not (an answer in
/// error said both that and « Jellyfin answered with an error » before, B3-16), with « Try again », which looks for a way
/// to Jellyfin again first.
struct PageFailure: View {
    let error: Error
    let retry: () async -> Void

    var body: some View {
        EmptyState(symbol: Messages.symbol(error), title: Text(verbatim: Messages.title(error)), text: Text(verbatim: Messages.text(error))) {
            TryAgain(action: retry)
        }
    }
}

/// The next page of a grid that failed: said under it, asked again by a touch.
struct MoreFailure: View {
    /// What the identifiers of the UI tests start with.
    let id: String
    let retry: () async -> Void

    var body: some View {
        VStack(spacing: 10) {
            Label("The next titles couldn’t be loaded", systemImage: "wifi.exclamationmark")
                .font(MiraFont.callout)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
            TryAgain(action: retry).accessibilityIdentifier("\(id).more.retry")
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 20)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("\(id).more.failed")
    }
}

private struct TryAgain: View {
    let action: () async -> Void

    var body: some View {
        Button {
            Task {
                await Way.shared.retry()
                await action()
            }
        } label: { Text("Try again").font(MiraFont.headline).padding(.horizontal, 8) }
            .buttonStyle(.glass)
    }
}
