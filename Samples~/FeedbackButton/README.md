# Feedback Button

Add the **Xpo › Feedback Button** component to any GameObject in a scene where the
Feedback Center client is initialized (by a *Feedback Setup* component or
`XpoFeedback.Initialize`).

Players get a **Feedback** button in a screen corner and the **F8** hotkey. Both open a
form with a category, a message and an optional 1–5 rating. Configure labels,
categories, the corner, the hotkey and pausing in the Inspector, or turn the corner
button off and call `Open()` from your own menu.

See the package README for building a form in your game's own style.
