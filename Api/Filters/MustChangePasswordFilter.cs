using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Nemedi.CRM.Api.Filters;

/// <summary>
/// Bloqueo de contraseña temporal: mientras el token traiga el claim
/// must_change_pwd (usuario creado con contraseña temporal), solo se permite
/// AuthController (login / me / logout / change-password). El resto responde
/// 403 con código PASSWORD_CHANGE_REQUIRED para que el front redirija al
/// formulario de cambio. Al cambiarla, /v1/auth/change-password emite un
/// token nuevo sin el claim.
/// </summary>
public class MustChangePasswordFilter : IAuthorizationFilter {
    public void OnAuthorization(AuthorizationFilterContext context) {
        var user = context.HttpContext.User;
        if (user?.Identity?.IsAuthenticated != true) return;
        if (!user.HasClaim("must_change_pwd", "true")) return;

        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor) return;
        if (string.Equals(descriptor.ControllerName, "Auth", StringComparison.OrdinalIgnoreCase)) return;

        context.Result = new ObjectResult(new {
            error = "Debe cambiar su contraseña temporal antes de continuar.",
            code = "PASSWORD_CHANGE_REQUIRED"
        }) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
