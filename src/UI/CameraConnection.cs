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
        string connectedDevice;
        bool trackingCamera=true, refreshBeforeBank;
        int connectionChange;

        void InvalidateBankScans()
        {
            Array.Clear(scanned,0,scanned.Length);
            pendingBank=null;
            if(synced) { synced=false; RefreshCamera(); }
        }

        // Keep the last complete copies for offline use, but never trust them
        // as a live scan after a disconnect, even if the device ID repeats.
        void CameraUnavailable()
        {
            connectionChange++;
            connectedDevice=null;
            refreshBeforeBank=false;
            InvalidateBankScans();
            SetUsbModel(null);
        }

        internal void CameraDeviceChanged(string deviceId,bool present)
        {
            if(!Win.IsVisible) return;
            if(present)
            {
                if(connectedDevice!=null) return;
                connectedDevice=deviceId;
                cameraChecked=false;
                // Defer all USB access until an explicit selection or a normal refresh.
                refreshBeforeBank=State.Camera!=null;
            }
            else if(string.Equals(connectedDevice,deviceId,StringComparison.OrdinalIgnoreCase))
            {
                approvedCamera=null;
                CameraUnavailable();
            }
        }

        IPtp OpenCamera(bool automatic=false, bool writingBank=false)
        {
            IPtp camera;
            try { camera=openCamera(); }
            catch
            {
                // Discovery can fail before Windows delivers a removal notification.
                // An ordinary Dispose after a successful operation never comes here.
                Win.Dispatcher.Invoke(InvalidateBankScans);
                throw;
            }
            try
            {
                string model=camera.Model ?? "";
                string id=camera.DeviceId;
                bool allowed=Win.Dispatcher.Invoke(()=>AllowCamera(id,model,automatic,writingBank));
                if(!allowed) throw new OperationCanceledException();
                return camera;
            }
            catch { camera.Dispose(); throw; }
        }

        bool AllowCamera(string deviceId,string model,bool automatic,bool writingBank)
        {
            string key=CameraModel.Key(model)+"|"+deviceId;
            connectedDevice=deviceId;
            if(!string.Equals(approvedCamera,key,StringComparison.OrdinalIgnoreCase))
            {
                approvedCamera=null;
                InvalidateBankScans();
                if(!CameraModel.IsTested(model))
                {
                    if(automatic && declinedCamera==key) return false;
                    int session=connectionChange;
                    if(!ConfirmCamera(model))
                    {
                        declinedCamera=key;
                        Note(L.T("Подключение к камере отменено."));
                        return false;
                    }
                    if(session!=connectionChange) return false;
                }
                approvedCamera=key;
                declinedCamera=null;
            }
            if(!synced && State.CameraSource!=null) refreshBeforeBank=true;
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
