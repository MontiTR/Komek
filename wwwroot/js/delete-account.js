import { post, del, session } from "./api.js";
import { $, busy } from "./ui.js";

const f = $("#f");
f.onsubmit = (e) => {
  e.preventDefault();
  busy(f.querySelector("button"), async () => {
    const r = await post("/api/auth/login", { name: f.name.value, password: f.password.value });
    session.set(r.token);
    try {
      await del("/api/me", { password: f.password.value });
      f.remove();
      $("#result").innerHTML = "<b>✅ Аккаунт удалён.</b> Спасибо, что были с нами.";
    } finally {
      session.set("");
    }
  });
};
