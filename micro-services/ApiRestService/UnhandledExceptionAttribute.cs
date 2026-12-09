////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc;
using SharedLib;

namespace ApiRestService;

/// <summary>
/// 
/// </summary>
public class UnhandledExceptionAttribute(ILogger<UnhandledExceptionAttribute> logger) : ExceptionFilterAttribute
{
    /// <summary>
    /// 
    /// </summary>
    public override async Task OnExceptionAsync(ExceptionContext context)
    {
        string _guid = Guid.NewGuid().ToString();
        logger.LogError(context.Exception, $"{nameof(UnhandledExceptionAttribute)} - {_guid}");
        context.Result ??= new BadRequestObjectResult(ResponseBaseModel.CreateError($"Необработанная ошибка api сервера - {_guid}"));
        context.ExceptionHandled = true;
        await base.OnExceptionAsync(context);
    }
}