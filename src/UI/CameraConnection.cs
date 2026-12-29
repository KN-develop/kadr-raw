using System;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // The app opens a new WPD session for every operation, including auto proof.
        // Keep consent in this window only, and never transfer it to another body.
        string approvedCamera, declinedCamera, usbModel;

        IPtp OpenCamera(bool automatic=false, bool writingBank=false)
        {
            var camera=openCamera();
            try
            {
                string model=camera.Model ?? "";
                string key=CameraModel.Key(model)+"|"+camera.DeviceId;
                bool allowed=Win.Dispatcher.Invoke(()=>AllowCamera(key,model,automatic,writingBank));
                if(!allowed) throw new OperationCanceledException();
                return camera;
            }
            catch { camera.Dispose(); throw; }
        }

        bool AllowCamera(string key,string model,bool automatic,bool writingBank)
        {
            if(approvedCamera!=key)
            {
                approvedCamera=null;
                if(synced) { synced=false; RefreshCamera(); }
                if(!CameraModel.IsTested(model))
                {
                    if(automatic && declinedCamera==key) return false;
                    if(!ConfirmCamera(model))
                    {
                        declinedCamera=key;
                        Note(L.T("Подключение к камере отменено."));
                        return false;
                    }
                }
                approvedCamera=key;
                declinedCamera=null;
            }
            // A bank selected before a camera swap belongs to the previous device.
            if(writingBank && !synced)
                throw new InvalidOperationException(L.T("Подключена другая камера. Запись отменена."));
            SetUsbModel(model);
            return true;
        }

        bool ConfirmCamera(string model)
        {
            var panel=new StackPanel { Margin=new Thickness(22) };
            var dialog=Dialog(L.T("Совместимость камеры"),panel,430);
            dialog.Name="CameraCompatibility";
            var heading=Text(string.IsNullOrEmpty(model) ? L.T("Камера FUJIFILM по USB") : "FUJIFILM "+model,17,Gold);
            heading.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(heading);
            var message=Text(L.T("Совместимость с этой моделью не проверена. Некоторые функции могут работать некорректно. Продолжить?"),14);
            message.TextWrapping=TextWrapping.Wrap;
            message.Margin=new Thickness(0,10,0,20);
            panel.Children.Add(message);
            var row=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close());
            cancel.IsCancel=true;
            cancel.Margin=new Thickness(8,0,0,0);
            Dock(row,cancel,System.Windows.Controls.Dock.Right);
            var proceed=Btn(L.T("Продолжить"),delegate { dialog.DialogResult=true; });
            proceed.Name="ContinueCamera";
            proceed.Style=(Style)Win.FindResource("accent");
            row.Children.Add(proceed);
            panel.Children.Add(row);
            return dialog.ShowDialog()==true;
        }

        void SetUsbModel(string model)
        {
            usbModel=model;
            T("Usb").Text=model==null ? L.T("Проверить USB") :
                (model.Length==0 ? "FUJIFILM" : model)+"   ·   USB";
        }

    }
}
