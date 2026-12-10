const profile = document.querySelector("#cv");

if (profile) {
    for (const link of document.querySelectorAll("[data-open-profile]")) {
        link.addEventListener("click", () => { profile.open = true; });
    }

    if (location.hash === "#cv") profile.open = true;
}

const results = document.querySelector("[data-search-complete]");
const invalidField = document.querySelector(".input-validation-error");
if (invalidField) {
    invalidField.focus();
} else if (results) {
    results.scrollIntoView();
}
